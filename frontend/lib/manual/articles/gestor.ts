import type { ManualArticle } from "../types";

export const GESTOR_ARTICLES: ManualArticle[] = [
  {
    slug: "1-gestor/1-inicio",
    title: "Inicio (Dashboard)",
    audience: "Gestor",
    sectionId: "gestor",
    keywords: [
      "dashboard",
      "inicio",
      "fab",
      "resumen",
      "gestor",
      "indicadores",
      "kpi",
      "banner",
      "banners",
      "carrusel",
      "comparendos",
      "resoluciones",
      "alcance de red",
      "toda la red",
    ],
    summary: "Qué ves al entrar como Gestor, para qué sirve el Dashboard y cómo orientarte.",
    blocks: [
      {
        id: "que-es",
        title: "1. Qué es el Inicio",
        paragraphs: [
          "El botón central flotante (FAB) «Inicio Trámites» abre el Dashboard. Es tu punto de partida después de iniciar sesión.",
          "Arriba encontrarás un carrusel: un slide de bienvenida fijo y, detrás, los banners que la plataforma tenga activos para tu compañía (novedades, avisos, campañas). Tú no los administras; si no hay ninguno activo, el carrusel solo muestra el slide de bienvenida.",
          "Debajo verás el resumen operativo de tu compañía: volumen de trámites, distribución por estado y seguimiento operativo. No aparece como píldora del dock inferior; siempre está disponible desde el FAB.",
          "El volumen se resume en cinco tarjetas: Total trámites, Matrículas, Traspasos, Otros Trámites (cualquier trámite que no sea matrícula ni traspaso) y Completados.",
        ],
        media: [
          {
            kind: "image",
            src: "/manual/screenshots/dashboard-gestor.png",
            alt: "Dashboard de FLIT con los indicadores de trámites, la distribución por estado, las validaciones biométricas y el seguimiento operativo",
            caption: "El Inicio: indicadores del periodo, distribución por estado y seguimiento operativo.",
          },
        ],
      },
      {
        id: "modulos-activos",
        title: "2. Tarjetas de módulo (Comparendos y Resoluciones)",
        paragraphs: [
          "Si tu compañía activó los módulos Comparendos y/o Resoluciones (configuración de tu Administrador), verás una tarjeta por cada uno con su propio resumen. Si ninguno está activo, esas tarjetas no aparecen.",
        ],
      },
      {
        id: "cuando-usar",
        title: "3. Cuándo usarlo",
        paragraphs: [],
        bullets: [
          "Antes de abrir Trámites, para tener contexto del día o la semana.",
          "Para verificar que entraste con la compañía correcta (su nombre aparece en la barra superior).",
          "Como atajo de regreso desde cualquier módulo: un clic en el FAB te devuelve al inicio.",
        ],
      },
      {
        id: "alcance-red",
        title: "4. Selector de alcance de red (solo cabezas de red)",
        paragraphs: [
          "Si tu compañía es cabeza de una red (Concesión o Marca Blanca), verás un selector para elegir entre «Mi compañía» y «Toda la red» (o un cliente puntual). Con la red elegida, los indicadores del Inicio cambian a los agregados de tus clientes; tu preferencia se recuerda la próxima vez que entres.",
        ],
      },
      {
        id: "comparendos-por-nit",
        title: "5. Estado de Comparendos y de Resoluciones por NIT",
        paragraphs: [
          "Si tu compañía tiene contratada la Gestión de Comparendos, al final del Inicio aparecen dos secciones: «Estado de Comparendos» y «Estado de Resoluciones». Cada una muestra una tarjeta por cada NIT que tu compañía monitorea. Si tu compañía no tiene ese producto, no verás ninguna de las dos.",
          "Cada tarjeta trae la razón social, el tipo y número del documento (por ejemplo «NIT - 900111222-7»), el valor en pesos como cifra principal y debajo la cantidad («7 comparendos», «1 resolución»). Si un NIT no tiene ninguno, el valor es $ 0 y la cantidad 0.",
          "Toda la tarjeta es un enlace (al pie dice «Más información →») y abre el listado de ese NIT: los comparendos desde «Estado de Comparendos» y las resoluciones desde «Estado de Resoluciones». Arriba ves la razón social, el NIT con su dígito de verificación y el total (el mismo de la tarjeta), las pestañas «Comparendos» y «Resoluciones» para pasar de una lista a la otra, y el enlace «Volver al inicio» (el Super Admin regresa con la compañía que había elegido). Si tu usuario tiene acceso a la suite de Comparendos, en el listado de comparendos cada número (con una flecha ↗) abre el detalle de ese comparendo en Comparendos, en una pestaña nueva; si no tienes acceso, el número se ve como texto.",
          "El listado de comparendos muestra número, fecha, placa, infracción, organismo, estado legal y valor. El de resoluciones muestra número, fecha, comparendo de origen, secretaría, estado y valor. Se pagina de a 10, 20, 30 o 50 filas. Si el NIT no tiene registros verás un aviso, y si Comparendos no responde, un aviso con el botón «Reintentar». La barra de filtros trae un campo de texto (número o placa en comparendos; número o comparendo de origen en resoluciones), un periodo de fechas y «+ Filtro» para agregar Estado y Organismo/Secretaría. Los filtros activos aparecen como chips y «Limpiar» los quita todos. El estado se ve como chip de color y los textos largos se truncan.",
          "Mientras la información carga ves un indicador de espera. Si Comparendos no responde, estas secciones muestran un aviso con el botón «Reintentar» y el resto del Inicio sigue funcionando. Si no hay documentos monitoreados, verás «No hay información».",
          "Si eres Super Admin, estas secciones aparecen cuando eliges una compañía en el Inicio y muestran los NITs de esa compañía. Los usuarios de un Organismo de Tránsito no las ven.",
        ],
      },
      {
        id: "permisos",
        title: "6. Permisos y visibilidad",
        paragraphs: [
          "Si tu rol no tiene permiso para ver el Inicio, el FAB sigue visible pero algunos widgets pueden estar vacíos o no cargar datos.",
        ],
        callouts: [
          {
            variant: "tip",
            text: "Si eres Radicador (operador típico), tu foco diario será Trámites; el Dashboard es complementario.",
          },
        ],
      },
    ],
  },
  {
    slug: "1-gestor/2-crear-tramite",
    title: "Cómo crear un trámite",
    audience: "Gestor",
    sectionId: "gestor",
    keywords: [
      "crear tramite",
      "nuevo tramite",
      "matricula",
      "traspaso",
      "wizard",
      "radicar",
      "gestor",
      "como creo un tramite",
      "iniciar tramite",
      "terminos y condiciones",
      "carga masiva",
      "excel",
      "quien firmara el mandato",
      "sin mandatario configurado",
      "no se puede radicar mandatario",
      "quipux",
      "tramite quedo en preparado",
      "secretaria de transito matricula",
      "el runt no reporta el organismo",
      "vehiculo con placa asignada",
      "numero de serie",
      "vehiculo ya matriculado",
      "ir a traspaso",
    ],
    summary: "Guía paso a paso para iniciar un trámite desde el módulo Trámites.",
    blocks: [
      {
        id: "antes",
        title: "1. Antes de empezar",
        paragraphs: [
          "Confirma que tu compañía tiene habilitado el tipo de trámite (lo define su configuración operativa). Si la matrícula inicial está apagada, no verás esa modalidad al crear.",
          "Necesitas permiso tramites.create además de tramites.read. Sin create solo puedes consultar trámites existentes.",
          "Los permisos de ver y crear se otorgan por familia de trámite (Matrículas, Traspaso y Otros trámites). Solo verás las pestañas de las familias que puedes ver, y el asistente de «Nuevo trámite» solo ofrece las familias que puedes crear. Si tienes permiso para ver una familia pero no para crearla, puedes consultar sus trámites pero esa opción no aparece al crear. Si no puedes ver ninguna familia, al abrir Trámites volverás al inicio con el aviso «No tienes acceso a este módulo.».",
        ],
        bullets: [
          "Ten a mano documentos de identidad de las partes (vendedor, comprador, mandante, etc.).",
          "Para traspaso: placa del vehículo. Para matrícula: VIN (17 caracteres) o número de serie (6 a 16 letras y números).",
          "Verifica conexión estable: consultas RUNT/SIMIT pueden bloquear pasos si fallan.",
        ],
      },
      {
        id: "pasos",
        title: "2. Pasos para crear",
        paragraphs: [],
        bullets: [
          "Abre Trámites desde el dock inferior.",
          "Pulsa «Nuevo trámite». Antes de continuar debes aceptar los Términos y Condiciones (casilla con enlace al documento vigente); la aceptación queda registrada con el trámite.",
          "El sistema crea una instancia en estado Borrador y te lleva al asistente; el tipo de trámite se elige dentro del paso 1.",
          "En matrícula, el campo «Número VIN» acepta un VIN de 17 caracteres o un número de serie de 6 a 16 letras y números. Si escribes una serie, debajo verás «Se consultará como número de serie.». Con menos de 6 caracteres aparece «Ingresa un VIN de 17 caracteres o un número de serie de 6 a 16.».",
          "Si el RUNT o FLIT reportan que el vehículo ya está matriculado, sale el aviso «Vehículo ya matriculado» con el organismo de tránsito y la fecha de registro. Puedes pulsar «Cancelar» (el trámite sigue bloqueado) o «Ir a traspaso», que abre un traspaso nuevo desde cero. La opción de forzar la matrícula es solo del Admin FLIT.",
          "En matrícula, después de consultar el VIN, la tarjeta «Organismo de Tránsito y Radicación» indica dónde se radica. Si el vehículo no tiene placa, escoge la secretaría y el dígito de preasignación. En motos y clases equivalentes (motocicleta, cuatrimoto, cuadriciclo, ciclomotor, motocarro, mototriciclo y tricimoto) la preferencia dice «Inicia en N»; en las demás clases, y mientras no hayas escogido la clase, dice «Termina en N». Si ya tiene placa y el RUNT reporta su organismo, ambos se muestran sin poder cambiarlos. Si tiene placa pero el RUNT no reporta el organismo, verás «El RUNT no reporta el organismo de tránsito del vehículo» y debes escoger la secretaría para poder continuar.",
          "En los pasos de actores, una persona natural se consulta en el RUNT con «Consultar RUNT». Si el RUNT no entrega sus datos, se abre una ventana para escribir Nombres y Apellidos: marca la casilla de verificación y pulsa «Confirmar datos». Quedas como responsable de esos datos: la persona debe estar inscrita en el RUNT o el organismo de tránsito no aprobará el trámite. Aplica a comprador, vendedor, locatario y representante legal. Las multas se consultan igual en SIMIT: verás el paz y salvo o el detalle de las multas y, si SIMIT no responde, «No fue posible consultar las multas en SIMIT».",
          "Si aparece «El RUNT no está respondiendo», vuelve a consultar en unos minutos. En ese caso no se pueden escribir los datos a mano. Si cambias el documento de una persona ya consultada o guardada, se borran su nombre, correo, teléfono, ciudad y dirección para que escribas los de la nueva.",
          "Completa cada paso que el servidor expone: actores, datos del vehículo, consultas externas (RUNT, SIMIT, RUES…), adjuntos, validación de identidad si aplica.",
          "Revisa los bloqueos en la barra del asistente. Solo cuando estén resueltos podrás firmar o radicar.",
        ],
        media: [
          {
            kind: "diagram",
            id: "flujo-crear-tramite",
            alt: "Diagrama del flujo de un trámite: elegir tipo, completar actores y vehículo, cargar documentos, resolver identidad y firmas, radicar y esperar la decisión del organismo, con retorno a subsanar si es rechazado",
            caption: "El recorrido completo de un trámite, de Borrador a la decisión del organismo.",
          },
        ],
        callouts: [
          {
            variant: "info",
            title: "Carga masiva",
            text: "En el botón «Acciones ▾» de la barra del listado (a la derecha, junto a «Exportar») está «Carga masiva», para crear varios trámites de una sola vez desde un Excel. Consulta el artículo «Carga masiva de trámites» para el paso a paso completo.",
          },
          {
            variant: "info",
            title: "Cargar documentos de varios trámites",
            text: "Marca borradores o trámites en subsanación y pulsa «Cargar documentos» en la barra de selección para subirles los documentos que les faltan, sin abrirlos uno por uno. Consulta el artículo «Cargar documentos de varios trámites a la vez».",
          },
        ],
      },
      {
        id: "wizard",
        title: "3. Cómo funciona el asistente",
        paragraphs: [
          "Los pasos, campos y reglas que ves en el asistente los define el sistema según el tipo de trámite, el organismo de tránsito y lo que ya completaste; no son siempre los mismos ni algo que el gestor pueda reordenar.",
          "Matrícula y traspaso difieren en actores, consultas y documentos. No asumas que un trámite anterior sirve como plantilla exacta.",
        ],
        callouts: [
          {
            variant: "warning",
            title: "Importante",
            text: "No cierres el navegador con datos sin guardar. Los campos se persisten por paso, pero un bloqueo de red puede dejar un paso incompleto.",
          },
        ],
      },
      {
        id: "firmante-mandato",
        title: "4. Quién firmará el mandato",
        paragraphs: [
          "En el último paso del asistente (Resumen) ves, en solo lectura, una frase con quién firmará el contrato de mandato y cómo: «María López firmará el contrato de mandato con la firma que ya tiene guardada» o «María López firmará el contrato de mandato validando su identidad». Tú no eliges al mandatario: lo define el organismo de tránsito, o el Administrador de tu compañía desde su pestaña «Mandatarios».",
          "Si tu compañía no tiene mandatario propio pero hay uno asociado a ella desde otra compañía, la misma frase añade «Es el mandatario asociado a tu compañía». Solo se muestra quién firma: nunca el nombre de la otra compañía ni su documento de identidad.",
          "Si no hay un mandatario válido, el Resumen te lo avisa con el motivo (por ejemplo, sin mandatario registrado, fuera de vigencia o con la firma o la validación de identidad vencida) y a quién pedirle que lo configure.",
        ],
        bullets: [
          "Alerta roja «Sin mandatario configurado — no se puede radicar»: el botón «Finalizar y enviar trámite» queda deshabilitado hasta que el organismo o tu Administrador lo configure; al resolverlo, reabre el Resumen.",
          "Alerta amarilla «Sin mandatario configurado»: es solo una advertencia; puedes radicar, pero conviene pedir que lo configuren.",
          "Si el Resumen no muestra ni indicador ni alerta (mandato abierto o institucional, sin organismo elegido, o no se pudo consultar), puedes seguir; el sistema revisa el mandatario al radicar y, si falta, te explica el motivo.",
        ],
      },
      {
        id: "despues",
        title: "5. Después de radicar",
        paragraphs: [
          "Un traspaso u otro trámite con placa pasa a Entregado (en revisión del organismo) y de ahí a Aprobado, Rechazado o En subsanación.",
          "Una matrícula inicial puede tomar la ruta de placa: Preasignación → Asignado → Entregado. Consulta «Matrícula inicial: ruta de placa» para saber qué te corresponde en cada estado.",
          "Si el organismo recibe los trámites por Quipux, al enviar verás «¡Trámite enviado!» y el aviso «El trámite quedó en cola para radicarse por Quipux ante el organismo de tránsito». El trámite sigue en Preparado mientras la plataforma lo radica en Quipux, y cambia de estado cuando Quipux lo confirma. No tienes que volver a enviarlo; si pasa mucho tiempo sin cambiar, repórtalo a soporte.",
          "Haz seguimiento desde el listado (búsqueda por radicado, placa o VIN) o pregúntale a DR. FLIT.",
        ],
        callouts: [
          {
            variant: "info",
            title: "Si el expediente tarda en generarse",
            text: "Al enviar, la plataforma genera el expediente consolidado (FUR y documentos). Si tarda o falla por un problema momentáneo, el trámite se envía igual al organismo y verás «Trámite enviado al OT. El expediente consolidado se está generando y estará disponible en unos minutos.». No tienes que volver a enviarlo. Si en cambio falta un documento obligatorio, verás «No se puede radicar: Expediente incompleto» con lo que falta, y el trámite no se envía hasta que lo cargues.",
          },
        ],
      },
    ],
  },
  {
    slug: "1-gestor/3-documentos-tramite",
    title: "Documentos que necesitas para un trámite",
    audience: "Gestor",
    sectionId: "gestor",
    keywords: [
      "documentos",
      "requisitos documentales",
      "adjuntos",
      "cedula",
      "fur",
      "mandato",
      "que documentos",
      "necesito para",
      "matricula documentos",
      "traspaso documentos",
      "otros documentos",
      "varios archivos",
      "eliminar documento",
      "cargar documentos de varios tramites",
    ],
    summary: "Cómo conocer los documentos exigidos, dónde cargarlos y buenas prácticas.",
    blocks: [
      {
        id: "donde",
        title: "1. Dónde se definen los requisitos",
        paragraphs: [
          "Los documentos que te pide el sistema salen del catálogo del tipo de trámite y pueden tener ajustes propios de cada Organismo de Tránsito.",
          "En el paso Documentos del asistente, la sección de adjuntos lista los obligatorios y opcionales antes de permitir radicación. Lo que no aparece ahí no debería pedírtelo el sistema para ese trámite.",
        ],
      },
      {
        id: "comunes",
        title: "2. Documentos frecuentes por contexto",
        paragraphs: [],
        bullets: [
          "Identificación: cédula de ciudadanía o documento equivalente de propietario, comprador o apoderado.",
          "Matrícula inicial: factura o documento de origen, SOAT si aplica en el paso, mandato cuando actúa un tercero.",
          "Traspaso: contrato o soporte de compraventa, mandato de traspaso, documentos de prenda si hay gravamen.",
          "FUR: el sistema puede generarlo; revisa casillas según Resolución Mintransporte (Anexo 46).",
        ],
      },
      {
        id: "carga",
        title: "3. Cómo cargar adjuntos",
        paragraphs: [
          "Usa el paso Documentos del asistente para subir cada archivo. Formatos típicos: PDF, JPG, PNG.",
          "Un nombre descriptivo ayuda al revisor del organismo. Evita fotos borrosas o PDFs protegidos con contraseña.",
          "En casi todas las casillas cabe un solo archivo: «Reemplazar archivo» cambia el que había por el nuevo.",
          "Las casillas «Otro» y «Anexos generales» admiten varios archivos. Cada archivo aparece en su propia fila, con su fecha, el ojo para verlo y «Eliminar». Para sumar uno, pulsa «Agregar otro documento»: el nuevo se añade y los anteriores se quedan. Si cargaste uno por error, elimínalo en su fila; agregar el correcto no lo quita. Todos los archivos de estas casillas van en el consolidado que recibe el organismo.",
          "Impronta: si tu compañía tiene deshabilitada la generación de improntas, el sistema no la genera ni ofrece «Generar impronta». En la casilla de la impronta verás «Cargue la impronta; no se genera automáticamente» y debes adjuntarla tú. Si es obligatoria, no podrás radicar hasta cargarla.",
        ],
        callouts: [
          {
            variant: "tip",
            text: "Si el OT añadió un requisito específico en su hub, lo verás reflejado en la instancia aunque no esté en este manual genérico.",
          },
        ],
      },
      {
        id: "errores",
        title: "4. Errores comunes",
        paragraphs: [],
        bullets: [
          "Documento ilegible → vuelve a escanear o fotografiar con buena luz.",
          "Persona equivocada en el mandato → verifica actores antes de adjuntar.",
          "Falta un obligatorio → el asistente bloquea el avance hasta que lo completes.",
          "El organismo rechazó un archivo de «Otro» → en la subsanación, elimina el archivo errado en su fila y agrega el corregido; si solo agregas el nuevo, el errado sigue en el expediente.",
        ],
      },
    ],
  },
  {
    slug: "1-gestor/4-prevalidacion",
    title: "Cómo enviar una prevalidación",
    audience: "Gestor",
    sectionId: "gestor",
    keywords: [
      "prevalidacion",
      "pre validacion",
      "identidad",
      "biometrica",
      "kyverum",
      "enviar prevalidacion",
      "validacion identidad",
    ],
    summary: "Flujo de validación de identidad biométrica antes o durante la radicación.",
    blocks: [
      {
        id: "que-es",
        title: "1. Qué es la prevalidación",
        paragraphs: [
          "Es la verificación de identidad de las partes del trámite (propietario, comprador, mandatario, etc.) mediante proveedor biométrico (Kyverum). Algunos tipos de trámite la exigen como puerta antes de radicar. La excepción es la matrícula inicial que se radica directamente ante el organismo de tránsito y todavía no tiene placa: esa se puede enviar sin la firma, y la firma se exige cuando el trámite ya tiene placa. No aplica si el organismo recibe los trámites por Quipux ni en los demás tipos de trámite.",
        ],
      },
      {
        id: "flujo",
        title: "2. Flujo general",
        paragraphs: [],
        bullets: [
          "Desde el wizard, en el paso de identidad, se invita a cada parte: el enlace de validación le llega por correo.",
          "El enlace de captura le llega a la persona por correo; la pantalla no lo muestra ni se puede copiar. Si no le llegó, usa «Reenviar validación».",
          "«Reenviar validación» también sirve con la validación «En proceso» (por ejemplo, si el correo estaba mal): el enlace anterior deja de funcionar y se envía uno nuevo. Lo encuentras en «Acciones» de la fila y, como botón «Reenviar validación», en la pestaña «Resumen» del detalle de la persona, en la sesión más reciente. No aparece si la validación está aprobada y vigente (en ese caso, sin trámite, se ofrece «Nueva prevalidación»). Sí aparece cuando venció: en una prevalidación, y en un trámite que no conserve la firma si tienes el permiso. La validación de un mandatario también se puede reenviar desde «Acciones» si eres Super Admin o Administrador de Compañía y todavía no fue aprobada; una vez aprobada, su vigencia la define el rango del mandatario.",
          "En el detalle de cada sesión ves el «ID de Verify» y la «Referencia en Verify» (el número del trámite que se le envía al proveedor), cada uno con su botón de copiar y una línea que explica qué es: el ID de Verify identifica la validación en el proveedor y sirve para buscarla allá; la referencia es el ID del trámite que FLIT le envía al crearla (sin trámite no hay). Sirven para dar soporte con el proveedor.",
          "La persona completa el flujo biométrico en el dispositivo indicado. Si el proveedor no está disponible para esa persona, completa una captura manual de cinco pasos (Datos, Rostro, Frente, Atrás y Firma) desde su celular o computador. En el paso Rostro, después de la foto, hace una prueba de vida: gira la cabeza despacio hacia su derecha y luego hacia su izquierda cuando se le indica, y la página toma una foto en cada giro sin que tenga que pulsar nada. Si el celular no puede detectar el giro o no lo logra tras tres intentos, puede continuar y la prueba queda marcada para revisión.",
          "En cualquier momento de esa página (también si la cámara falla o se niega el permiso, o si el enlace venció) la persona puede pulsar el enlace «¿Problemas? Solicita ayuda» que está al final de la tarjeta, escribir qué problema tiene y enviarlo. Se le recuerda no escribir su número de documento ni datos bancarios: no hace falta dar datos personales y soporte recibe su mensaje junto con el paso en el que estaba y la contacta. Al enviar ve «Recibimos tu solicitud. Soporte te contactará.» y, si ya hay número, «Caso #…»; si ya había pedido ayuda antes, su mensaje se suma a esa solicitud. Si pide ayuda muchas veces seguidas, se le pide esperar un momento. Si el enlace no existe, la página muestra el correo de soporte en lugar del enlace.",
          "Si el nombre o el correo quedaron mal: con trámite se corrigen desde el trámite; sin trámite, con «Editar» en el módulo Identidad.",
          "El estado vuelve al trámite: pendiente, aprobado, rechazado o vencido.",
          "Con todas las identidades aprobadas, el wizard puede quitar el bloqueo correspondiente.",
        ],
        media: [
          {
            kind: "diagram",
            id: "flujo-prevalidacion",
            alt: "Diagrama del flujo de una prevalidación: crearla, enviar el enlace al cliente, captura de fotos, y según el resultado usarla en trámites, reenviarla o gestionarla desde atascadas",
            caption: "El recorrido de una prevalidación, del envío del enlace al resultado.",
          },
        ],
      },
      {
        id: "estados",
        title: "3. Estados y qué hacer",
        paragraphs: [],
        bullets: [
          "Pendiente: reenvía el enlace o espera a que la persona complete el proceso.",
          "Aprobado: continúa con el wizard normalmente.",
          "Rechazado: revisa el motivo; puede requerir nuevo intento o documentación soporte.",
          "Vencido: genera una nueva invitación si el sistema lo permite. Si lo que venció es una identidad ya aprobada («Identidad vencida»), consulta «Cuando la identidad vence» en el artículo de seguimiento: el enlace nuevo no se envía solo.",
        ],
        callouts: [
          {
            variant: "info",
            text: "También puedes consultar validaciones desde el módulo Identidad (validaciones) si tu rol tiene permiso validaciones.read.",
          },
        ],
      },
    ],
  },
  {
    slug: "1-gestor/5-seguimiento",
    title: "Seguimiento, búsqueda y estados del trámite",
    audience: "Gestor",
    sectionId: "gestor",
    keywords: [
      "observaciones del fur",
      "observación entregado",
      "seguimiento",
      "estados",
      "borrador",
      "radicado",
      "buscar tramite",
      "busqueda",
      "filtros",
      "exportar a excel",
      "exportar tramites",
      "descargar excel",
      "consultas",
      "periodo",
      "prioritario",
      "exportar",
      "rechazado",
      "aprobado",
      "subsanacion",
      "entregado",
      "anulado",
      "modificaciones del tramite",
      "expediente",
      "trazabilidad",
      "reenviar validacion",
      "reenviar validacion de identidad",
      "identidad vencida",
      "vencio la identidad",
      "enviar validacion nueva",
      "copiar enlace",
      "corregir correo",
      "no le llego el correo",
      "copropietarios",
    ],
    summary:
      "Cómo encontrar un trámite (radicado, placa, VIN, filtros), qué significa cada estado, qué hacer en cada uno y cómo reenviar la validación de identidad a quien falta por firmar.",
    blocks: [
      {
        id: "buscar",
        title: "1. Buscar en el listado",
        paragraphs: [
          "En Trámites, la barra «Radicado, placa o VIN · varios con coma» busca en el servidor sobre todo el universo de tu compañía, no solo sobre la página visible. El radicado casa exacto (con o sin prefijo: FT1-0000012 o solo 12); placa, VIN, nombre o documento de las partes, organismo y compañía casan por texto parcial. Para buscar varios a la vez, sepáralos con coma (por ejemplo «AAA111, BBB222» o «FT1-0000012, FT1-0000013»): la lista trae los trámites que coincidan con cualquiera de ellos. Sin coma, la búsqueda funciona como siempre.",
          "La barra del listado se lee de izquierda a derecha. Arriba están las pestañas por familia (Todos, Matrículas, Traspaso, Otros trámites), cada una con su total, por ejemplo «Matrículas (256)»; ese total respeta la búsqueda y los filtros que tengas puestos. Debajo, a la izquierda, van el buscador y los botones claros «Periodo», «Filtros» (con el número de filtros aplicados) y «Columnas», más «Prioritarios». A la derecha están «Actualizar» (solo el icono), «Exportar» y el botón «Acciones ▾», que reúne «Cambio masivo a entregado» (si tienes ese permiso) y «Carga masiva». Los filtros aplicados se ven como chips debajo de la barra, y «Limpiar todo» los quita de una vez. «Periodo» acota por fecha de radicación (Hoy, Últimos 7/30/90 días, Mes actual, Mes anterior o Rango propio). «Filtros» abre las Consultas: eliges un campo del catálogo, un operador («es», «no es», «contiene», «está vacío», «tiene dato») y los valores. En Placa, VIN e ID/Radicado puedes poner varios valores separados por coma (por ejemplo «AAA111, BBB222») o uno por línea, o pegar una columna de Excel. Lo mismo vale para el filtro de cada columna (el embudo de la cabecera): varios valores separados por coma.",
        ],
        bullets: [
          "Las tarjetas por estado sobre la tabla filtran con un clic y cuentan el universo completo, no la página. Solo aparecen los estados de la pestaña activa: en Traspaso y Otros trámites no hay Preasignación ni Asignado.",
          "«Búsqueda rápida», debajo de las tarjetas, trae consultas frecuentes con un clic: en subsanación, rechazados desde preasignación, más de 5 o 10 días en gestión, sin firmas, mis trámites (los que tienes a tu cargo hoy), faltantes por aprobar, sin documento y pausados. No cambia lo que tengas en «+ Filtro».",
          "Los números de las tarjetas se actualizan solos cada minuto; la tabla no se mueve. Si cambió la tarjeta que estás viendo, aparece «Hay cambios — Actualizar».",
          "Columna «Marcas»: si el organismo recibe el trámite por Quipux, verás una etiqueta pequeña que dice en qué va: «QX · En cola» (se radica solo, espera la confirmación de Quipux), «QX · Radicado» (ya está en Quipux, esperando la decisión del organismo) o «QX · Falló», en rojo (Quipux no respondió y el trámite sigue en Preparado). Cuando el trámite ya está Aprobado o Rechazado no lleva etiqueta: su estado lo dice. Pasa el ratón sobre la etiqueta para ver qué significa; si tienes acceso a Log QX, un clic te lleva a la trazabilidad del envío.",
          "La estrella marca un trámite como prioritario; el botón «Prioritarios» los aísla y, sin orden explícito, van primero.",
          "«Exportar» genera un Excel con TODAS las filas que cumplen los filtros actuales, no solo las de pantalla.",
          "«Actualizar» (el botón con solo el icono, a la derecha) vuelve a traer los trámites sin que pierdas los filtros.",
          "Pulsa «Columnas» para elegir qué ver. Arrastra cada columna por su asa (⋮⋮) para cambiar el orden; con el teclado, ponte en el asa y usa las flechas ↑ y ↓. Para cambiar el ancho, arrastra el borde derecho de la cabecera; doble clic en ese borde la deja como estaba, y con el teclado usa ← y →. «Por defecto», arriba en el panel, vuelve a las columnas, al orden y a los anchos de siempre. Todo se guarda solo, por usuario y por tabla: al volver sigues viendo la tabla como la dejaste.",
          "En las pestañas «Todos» y «Matrículas» puedes activar la columna «Dígito de placa» desde «Columnas». Muestra el dígito que pidió el cliente al radicar sin placa: «Termina en 3» en carros, «Inicia en 7» en motos y motocarros, «Sin preferencia» si no pidió ninguno y «—» si el vehículo ya traía placa. En «Todos», las filas que no son matrícula quedan con la celda vacía. No viene activada por defecto y no aparece en las pestañas Traspaso ni Otros trámites.",
          "Desde «Columnas» también puedes activar «Motivo del rechazo». En los trámites rechazados muestra el motivo que escribió el organismo, en máximo 2 líneas; si es largo, «Ver completo» abre una ventanita con el texto íntegro. En los demás estados verás «—», y si un rechazo antiguo no guardó motivo, «Sin motivo registrado». No viene activada por defecto y, si está visible, también sale en el Excel.",
        ],
      },
      {
        id: "estados",
        title: "2. Estados de negocio y qué hacer",
        paragraphs: [
          "El chip de estado es el mismo en el listado, el detalle, la línea de tiempo y los correos.",
        ],
        bullets: [
          "Borrador: editable; complétalo y radícalo desde el detalle. Puedes anularlo si no va a continuar.",
          "Preparado: datos completos, listo para radicar. Si el organismo recibe por Quipux, también es el estado mientras el trámite espera en cola a que Quipux confirme la radicación.",
          "Preasignación (solo matrícula inicial en ruta larga): radicado sin placa; el organismo debe asignarla. Aún no está en su cola de decisión.",
          "Asignado: el organismo ya asignó la placa. Te toca gestionar SOAT e impuestos y pulsar «Enviar al OT» (acción de la fila).",
          "Entregado: en revisión del organismo de tránsito. En el detalle puedes escribir o corregir las «Observaciones del FUR» (hasta 2.000 caracteres): al pulsar «Guardar observación» el FUR se vuelve a generar con ese texto y la línea de tiempo registra «Observación del FUR actualizada» con quién la hizo y cuándo. En los demás estados la observación solo se lee.",
          "En subsanación: el organismo pide correcciones; corrige lo indicado desde el detalle y reenvía.",
          "Aprobado: decisión final favorable. Solo el Administrador de la compañía puede pedir revocatoria dentro de la ventana permitida.",
          "Rechazado: decisión desfavorable; revisa el motivo en el detalle. El distintivo «Rechazado preasignación» indica que el organismo rechazó antes de asignar la placa.",
          "Revocado: el organismo aprobó una solicitud de revocatoria; libera placa y VIN y deja histórica la documentación.",
          "Anulado: cerrado por la compañía antes de la decisión del organismo.",
        ],
        callouts: [
          {
            variant: "info",
            text: "Las acciones del menú de cada fila cambian con el estado: «Enviar al OT» solo aparece en Asignado; «Ver historial de la placa» solo si tienes el módulo Historial por placa.",
          },
        ],
      },
      {
        id: "detalle",
        title: "3. El detalle del trámite",
        paragraphs: [
          "Al abrir una fila entras al detalle: el asistente (si sigue en borrador), la línea de tiempo de estados con fecha y hora, los documentos del expediente (también desde «Ver documentos» en la fila, sin entrar al asistente) y las observaciones del organismo cuando las hay.",
          "Los documentos que genera FLIT (FUR, mandato, solicitud, certificados y consolidados) se ven y se descargan con el nombre «tipo_radicado_placa.pdf», por ejemplo «fur_FT1-0000101_AAA111.pdf». Si el trámite todavía no tiene placa, el nombre termina en «SIN-PLACA» y, cuando la recibe, la siguiente descarga ya la trae. Los documentos que subes tú conservan el nombre original del archivo. En «Ver documentos», «Descargar todo · Expediente consolidado (PDF)» baja el consolidado del trámite con ese nombre; si el trámite solo tiene el consolidado maestro del organismo, baja ese, solo para consulta.",
          "Dentro del trámite abierto, en cualquier estado, cada cambio queda registrado: fecha y hora de Colombia, quién lo hizo (su nombre y su compañía, o Sistema), el dato, el valor anterior y el nuevo. Una bandera de transformación (color, carrocería, combustible o blindaje) se lee Sí o No. En borrador o en subsanación está en el acordeón «Expediente — Trazabilidad cronológica» del resumen, del más reciente al más antiguo. En los demás estados, la sección Expediente usa esa misma lista. «Línea de Tiempo del Trámite» conserva sus tarjetas: el título es el dato, y dentro van gestor, correo, empresa, rol, fecha y hora, y el detalle con el valor anterior y el nuevo. La tarjeta de más abajo es la vigente. Si no hay cambios dice «Todavía no hay modificaciones»; si está cargando o falla, lo dice y puedes pulsar «Reintentar». «Ver más» trae el resto. El recuadro «Estado del trámite», si lo abres sin entrar al detalle, solo muestra el estado y los actos administrativos.",
          "Si el equipo FLIT actualizó un documento del trámite, el historial y la línea de tiempo muestran «Cambio de documento» con el nombre del documento, «Ejecutado por», el motivo y la fecha; la línea de tiempo trae además el archivo nuevo, con «Ver». En «Ver documentos» aparece solo el documento vigente; el que se reemplazó lo conserva el equipo FLIT. El consolidado anterior se retira: al abrirlo se arma de nuevo con el documento nuevo.",
          "Los documentos se abren en una pestaña nueva del navegador, a pantalla completa. El consolidado y el consolidado maestro se ven allí con su nombre «tipo_radicado_placa.pdf», y si los descargas desde el visor del navegador quedan con ese mismo nombre. Esa pestaña sirve por 5 minutos: si la recargas después, verás «El documento ya no está disponible. Vuelve a abrirlo desde FLIT.»; ábrelo de nuevo desde el trámite. Si el documento trae un aviso (por ejemplo «Documento final» del consolidado), aparece unos segundos en la pantalla donde estabas. Si no se puede abrir o ver, el aviso sale en la pantalla con «Descargar». Si tu navegador bloquea las ventanas emergentes, el documento se muestra en la misma pantalla.",
          "Todas las fechas de la plataforma se muestran en hora de Colombia con el formato DD/MM/YYYY HH:mm; las vigencias (SOAT, RTM, identidad) van sin hora.",
          "El panel del vehículo muestra también el Canal por el que entró el trámite y, si llegó del punto de atención de un organismo, el «OT del punto». En un trámite en borrador los verás en la barra superior del asistente. Son datos de solo lectura: los pone el sistema al crear el trámite.",
          "Si el trámite llegó del punto de atención ya pagado, el mismo panel muestra «Pagado en caja» con el valor, el medio (efectivo, datáfono, transferencia u otro) y la fecha, o «Sin cobro» si el total era $0. Ese trámite no se vuelve a cobrar.",
        ],
      },
      {
        id: "drflit",
        title: "4. Búsqueda con DR. FLIT",
        paragraphs: [
          "Abre el chat flotante y elige buscar por placa, VIN, trámite (radicado) o cliente (nombre o documento). Cada resultado muestra radicado, fecha de radicación, estado con una pista de qué sigue, y abre el detalle. Al buscar por placa también te ofrece el historial completo de esa placa.",
        ],
      },
      {
        id: "reenviar-validacion",
        title: "5. Reenviar la validación de identidad",
        paragraphs: [
          "Si una persona del trámite no recibió el correo de validación de identidad, o el correo estaba mal escrito, puedes reenviárselo desde el menú de la fila (tres rayas) → «Reenviar validación». La opción aparece si tu rol tiene el permiso «Reenviar validación de identidad»; el administrador de tu compañía puede asignarlo.",
          "Validar la identidad es firmar el trámite. Por eso el cuadro solo muestra a las personas que todavía no tienen firma en el trámite: si el comprador ya validó y el vendedor no, solo verás al vendedor. Quien validó pero tiene la identidad vencida, y el trámite no conserva su firma, también aparece, marcado con «Identidad vencida».",
        ],
        bullets: [
          "Paso 1: abre las tres rayas del trámite y elige «Reenviar validación».",
          "Paso 2: marca a quién reenviar. Hay una casilla por persona («Vendedor · nombre», «Comprador · nombre»); si hay varios propietarios, cada uno aparece por separado. Puedes marcar una o varias.",
          "Paso 3 (opcional): si el correo registrado está mal, escribe el correcto en «Nuevo correo» de esa persona. Se guarda en el trámite y en Validaciones de Identidad, y el enlace sale a ese correo. Si lo dejas vacío, se envía al correo de siempre.",
          "Paso 4: pulsa «Reenviar». El cuadro no se cierra: te muestra el resultado de cada persona (enviado o el motivo por el que no salió). El enlace llega a la persona por correo; no se muestra en pantalla.",
          "Matrícula: solo aparece el comprador. Otros trámites: aparecen las personas que ese trámite pide validar.",
          "Cada reenvío queda en el seguimiento del trámite: quién lo hizo, a qué persona y, si se corrigió, el correo anterior y el nuevo.",
          "Cuando se solicita la validación de identidad de una parte, el seguimiento muestra «Validación de identidad solicitada · Vendedor/Comprador», con quién la pidió, su rol y su compañía.",
          "Si el cliente pide ayuda desde la página de captura, el seguimiento muestra «El cliente solicitó ayuda · Vendedor/Comprador» con el número de caso (o «Caso en radicación» mientras se crea) y lo que escribió.",
        ],
        callouts: [
          {
            variant: "info",
            title: "Mensajes que puedes ver",
            text: "«El comprador ya firmó…» (matrícula y otros trámites, que tienen un solo actor) o «Comprador y vendedor ya firmaron…» (traspaso): todas las personas ya validaron. «Correo inválido.»: revisa el correo escrito. «El reenvío quedó en cola…»: el proveedor tuvo una falla momentánea y se reintenta solo; el enlace aparecerá después. «En validación manual…»: esa persona está en captura manual. Si el correo está mal, corrígelo en el paso de las partes del trámite y guarda: sale un enlace nuevo a ese correo.",
          },
          {
            variant: "tip",
            text: "Si una persona ya validó su identidad en otro trámite y sigue vigente, no aparece para reenviar: para este trámite ya cuenta como firmada.",
          },
          {
            variant: "warning",
            text: "Un trámite aprobado, anulado o revocado no admite reenviar la validación.",
          },
        ],
      },
      {
        id: "identidad-vencida",
        title: "6. Cuando la identidad vence",
        paragraphs: [
          "La identidad aprobada vence a los 30 días. Si el trámite conserva la firma, nada cambia. Si no la conserva, la persona deja de contar como firmada y verás «Identidad vencida» donde antes aparecía su firma.",
          "El enlace nuevo no se envía solo al vencer: lo envía alguien de tu compañía. En un trámite nuevo, el enlace se envía como siempre.",
        ],
        bullets: [
          "Aplica a trámites en borrador, en subsanación, preparados, en preasignación y asignados.",
          "Desde el listado: abre las tres rayas del trámite y elige «Reenviar validación». Necesitas el permiso «Reenviar validación de identidad».",
          "Desde el módulo Identidad (Validaciones de Identidad): usa «Reenviar validación» en la validación vencida, con el mismo permiso.",
          "En borrador o en subsanación, el gestor también puede hacerlo desde el paso de identidad del asistente: verá «La identidad venció y el trámite quedó sin firma.» y el botón «Reenviar validación».",
          "Cuando la persona apruebe la validación nueva, el trámite vuelve a quedar firmado por ella.",
          "El historial guarda «Identidad aprobada» e «Identidad vencida» con fecha y hora, incluso después de reenviar. En el trámite, haz clic en el estado de la persona: la validación actual aparece abierta y las anteriores en una línea cada una. En Validaciones, usa «Ver proceso».",
        ],
        media: [
          {
            kind: "image",
            src: "/manual/screenshots/identidad-vencida-listado.png",
            alt: "Listado de trámites con el comprador marcado como Identidad vencida y el menú de acciones abierto",
            caption: "En el listado verás «Identidad vencida» bajo la persona.",
          },
          {
            kind: "image",
            src: "/manual/screenshots/identidad-vencida-reenviar.png",
            alt: "Ventana Reenviar validación de identidad con las partes que tienen la identidad vencida y su correo registrado",
            caption: "Reenviar la validación desde el trámite.",
          },
          {
            kind: "image",
            src: "/manual/screenshots/identidad-vencida-asistente.png",
            alt: "Paso de identidad del asistente con el aviso Identidad vencida y el botón Reenviar validación",
            caption: "En borrador o subsanación también puedes enviarla desde el paso de identidad.",
          },
          {
            kind: "image",
            src: "/manual/screenshots/identidad-vencida-historial.png",
            alt: "Ventana de validación de identidad con la validación actual abierta y la anterior en una línea con sus fechas de aprobación y vencimiento",
            caption: "El historial conserva la aprobación anterior y la fecha en que venció.",
          },
        ],
        callouts: [
          {
            variant: "warning",
            title: "«Enviar al OT» con la identidad vencida",
            text: "No te deja continuar y te avisa que la identidad venció. No se envía ningún enlace a esa persona: usa «Reenviar validación» y, cuando firme, podrás enviar el trámite.",
          },
        ],
      },
    ],
  },
  {
    slug: "1-gestor/6-ayuda-dr-flit",
    title: "Ayuda con DR. FLIT (Gestor)",
    audience: "Gestor",
    sectionId: "gestor",
    keywords: [
      "dr flit",
      "chat",
      "necesito ayuda",
      "asistente",
      "documentacion",
      "soporte",
      "inteligencia artificial",
      "caso de soporte",
      "autorizacion de datos",
      "tope de mensajes",
    ],
    summary:
      "Escríbele con tus palabras: responde dudas citando este manual, busca trámites y radica casos de soporte sin salir de la plataforma.",
    blocks: [
      {
        id: "abrir",
        title: "1. Cómo abrir DR. FLIT y hablarle",
        paragraphs: [
          "El botón flotante del asistente está disponible en toda la aplicación cuando estás autenticado. Al abrirlo verás un saludo que te invita a escribir tu duda con tus propias palabras — no necesitas elegir ningún menú: escribe «¿cómo creo un traspaso?» o «me sale un error al firmar» y DR. FLIT entiende qué necesitas.",
          "Debajo del saludo tienes atajos: los chips de Gestión (Placa, VIN, Trámite, Cliente) para búsquedas directas, y la lista de Ayuda (Necesito ayuda, Normativa, Soporte).",
          "La conversación se conserva al cambiar de módulo y al cerrar el panel con la X. Solo «Terminar chat» la borra.",
        ],
      },
      {
        id: "autorizacion",
        title: "2. Autorización de datos (una sola vez)",
        paragraphs: [
          "La primera vez que uses el chat con inteligencia artificial o vayas a radicar un caso de soporte, DR. FLIT te pide autorizar el tratamiento de tus datos (Ley 1581 de 2012). Pulsa «Ver detalle» si quieres leer el texto completo y «Acepto y continuar» para seguir con lo que estabas haciendo.",
        ],
        bullets: [
          "Si eliges «Ahora no», nada se envía y puedes seguir usando Gestión, Necesito ayuda y Normativa sin inteligencia artificial; la conversación no se borra.",
          "Solo se pide una vez: aceptada la versión vigente, no vuelve a aparecer aunque termines el chat o entres desde otro navegador.",
          "No escribas datos personales (cédulas, teléfonos) en el chat; para el caso de soporte hay un formulario aparte que los protege.",
        ],
      },
      {
        id: "dudas",
        title: "3. Dudas: respuestas con base en este manual",
        paragraphs: [
          "Escribe tu pregunta y DR. FLIT responde con base en el manual funcional, citando al final los artículos de donde salió la respuesta — tarjetas con enlace directo para abrir la documentación completa. Si la pregunta no es clara, te hace una pregunta de seguimiento; si el manual no tiene la respuesta, te lo dice y te ofrece escalar a soporte.",
        ],
        bullets: [
          "«cómo creo un trámite de traspaso»",
          "«qué documentos necesito para matrícula»",
          "«cómo envío prevalidación»",
          "«qué significa asignado»",
        ],
        callouts: [
          {
            variant: "info",
            text: "El chat con inteligencia artificial tiene un tope diario de mensajes. DR. FLIT te avisa cuando te acercas y, si lo alcanzas, el menú completo sigue funcionando; al día siguiente el chat se reactiva solo.",
          },
          {
            variant: "tip",
            text: "Si el asistente no está disponible, no te quedas sin ayuda: responde el buscador del manual con una «respuesta rápida» y los enlaces a los artículos.",
          },
        ],
      },
      {
        id: "gestion",
        title: "4. Buscar trámites desde el chat",
        paragraphs: [
          "Pídelo con tus palabras — «busca la placa ABC123», «muéstrame el trámite 12» — y DR. FLIT te lleva directo a la búsqueda de Gestión sin que repitas nada. También puedes usar los chips: Placa, VIN, Trámite (radicado con o sin prefijo) o Cliente (nombre o documento).",
        ],
        callouts: [
          {
            variant: "info",
            text: "DR. FLIT busca dentro de tu alcance: tu compañía o, si eres cabeza de red y elegiste «Toda la red» en Trámites, también tus clientes. Y solo sugiere artículos que aplican a tu perfil.",
          },
        ],
      },
      {
        id: "soporte",
        title: "5. Radicar un caso de soporte sin salir del chat",
        paragraphs: [
          "Cuéntale el problema («me sale un error al firmar un trámite») y DR. FLIT abre el formulario del caso con tus datos ya precargados: correo, compañía y fecha. Tú completas el título, el detalle del error, el resultado que esperabas, con qué frecuencia pasa y la prioridad; si quieres, adjuntas imágenes o PDF.",
        ],
        bullets: [
          "Antes de enviar verás un resumen completo; nada se radica hasta que pulses «Confirmar y radicar caso».",
          "Al confirmar recibes tu número: «Tu caso #N quedó radicado». El equipo de soporte te responde al correo registrado.",
          "Si el sistema de soporte no responde en ese momento, verás los canales de contacto (correo de soporte) y podrás «Reintentar» o «Editar el caso» sin perder nada de lo que escribiste.",
        ],
        callouts: [
          {
            variant: "tip",
            text: "Para incidentes de producción o caídas de RUNT, el caso de soporte es el camino: llega directo al tablero del equipo FLIT con tu descripción y adjuntos.",
          },
        ],
      },
    ],
  },
  {
    slug: "1-gestor/7-ruta-placa",
    title: "Matrícula inicial: ruta de placa (corta y larga)",
    audience: "Gestor",
    sectionId: "gestor",
    keywords: [
      "ruta de placa",
      "ruta corta",
      "ruta larga",
      "preasignacion",
      "asignado",
      "enviar al ot",
      "digito de preferencia",
      "placa runt",
      "sin placa",
      "matricula inicial",
      "soat",
      "impuestos",
    ],
    summary:
      "Quién decide la ruta de una matrícula inicial, qué estados atraviesa y qué te corresponde hacer en cada uno.",
    blocks: [
      {
        id: "quien-decide",
        title: "1. La ruta la decide el RUNT",
        paragraphs: [
          "Al consultar el vehículo en el paso 1, FLIT lee el historial del RUNT. Si el vehículo ya tiene placa preasignada (registrado), el trámite va por Ruta Corta: la placa y el organismo vienen del RUNT y se muestran en solo lectura; no eliges secretaría ni dígito.",
          "Si el vehículo no tiene placa, va por Ruta Larga: eliges la secretaría y debes indicar un dígito de preferencia de placa (0-9) o «sin preferencia». En motos y clases equivalentes (motocicleta, cuatrimoto, cuadriciclo, ciclomotor, motocarro, mototriciclo y tricimoto) la preferencia dice «Inicia en N»; en las demás clases, y mientras no hayas escogido la clase, dice «Termina en N». El mismo texto se repite en el paso final antes de radicar. El dígito llega al organismo como guía; no garantiza la placa.",
        ],
        callouts: [
          {
            variant: "warning",
            text: "Si el organismo que trae el RUNT no está habilitado para tu compañía, el sistema lo indica con el nombre del organismo y no deja continuar hasta resolverlo con tu administrador.",
          },
        ],
      },
      {
        id: "estados",
        title: "2. Estados de la ruta larga",
        paragraphs: [],
        bullets: [
          "Preasignación: radicaste sin placa. Puedes enviar el trámite aunque el actor aún no haya firmado; el correo de validación de identidad le llega igual. El organismo tiene el trámite en su cola de «asignar placa». Tú esperas.",
          "Asignado: el organismo asignó la placa (recibes correo). Desde aquí la firma es obligatoria: si falta, «Enviar al OT» no deja continuar y se le notifica a la persona (salvo que falte porque su identidad venció: entonces no se envía nada solo y debes usar «Reenviar validación»). Gestiona SOAT e impuestos y, desde la fila del listado o el detalle, pulsa «Enviar al OT» confirmando los checks. En ese mismo modal puedes cargar el PDF del SOAT («Cargar PDF del SOAT») y el del impuesto departamental («Cargar PDF del impuesto departamental»); al cargar el del impuesto, el check «Impuesto departamental pagado» queda marcado. Si la compañía permite continuar sin SOAT vigente, verás una advertencia pero el envío procede.",
          "Entregado: ya está en la cola de decisión del organismo, como cualquier otro trámite.",
          "Rechazado con distintivo «Rechazado preasignación»: el organismo rechazó antes de asignar placa; el motivo está en el detalle. Puedes filtrar estos casos con el atajo «Rechazado desde preasignación» de la búsqueda rápida.",
        ],
      },
      {
        id: "cambios",
        title: "3. Qué ya no se hace",
        paragraphs: [
          "El gestor ya no elige placas del inventario del organismo en el paso de firma. Un borrador antiguo con placa elegida a mano la muestra y solo permite quitarla (vuelve a la Ruta Larga).",
        ],
      },
    ],
  },
  {
    slug: "1-gestor/8-identidad",
    title: "Identidad: validaciones biométricas",
    audience: "Gestor",
    sectionId: "gestor",
    keywords: [
      "identidad",
      "validaciones",
      "validacion de identidad",
      "biometria",
      "biometrica",
      "cedula",
      "vigencia",
      "enlace",
      "atascadas",
      "prevalidacion",
      "score",
      "red",
      "toda la red",
      "solo lectura",
      "vencer identidad",
      "vencer validacion",
      "repetir validacion",
      "quitar vigencia",
      "historial y tracking",
      "tracking de identidad",
      "identidad rechazada",
      "motivo de rechazo",
      "intentos con este enlace",
      "quien reenvio",
    ],
    summary:
      "Qué muestra el módulo Identidad, cómo buscar una persona, leer estados y vigencias, leer el historial de cada validación, desatascar una validación y quién puede vencer una identidad aprobada.",
    blocks: [
      {
        id: "que-es",
        title: "1. Qué es",
        paragraphs: [
          "El módulo Identidad (píldora «Identidad» del dock) lista todas las validaciones biométricas de tu compañía: las que nacen dentro de un trámite (por cada parte que firma) y las prevalidaciones sueltas que creaste sin trámite.",
          "Cada fila muestra la persona, su documento completo (tipo y número), correo, estado, los intentos del enlace vigente (por ejemplo «1 / 3 intentos»), la columna Rondas (cuántos enlaces se han enviado), score, si el enlace de captura sigue vigente, la vigencia de la validación y el trámite asociado si lo hay.",
        ],
      },
      {
        id: "buscar",
        title: "2. Buscar y filtrar",
        paragraphs: [],
        bullets: [
          "Busca por nombre completo o número de cédula.",
          "Filtra por estado (Aprobadas, En proceso, Rechazadas) desde las tarjetas superiores.",
          "«Vence en ≤ N días» encuentra validaciones cuya vigencia está por expirar: renuévalas antes de reutilizarlas en un trámite.",
          "Desde DR. FLIT: Buscar por cliente → «Ver validación de identidad».",
          "Pulsa «Columnas» para elegir qué ver. Arrastra cada columna por su asa (⋮⋮) para cambiar el orden; con el teclado, ponte en el asa y usa las flechas ↑ y ↓. Para cambiar el ancho, arrastra el borde derecho de la cabecera; doble clic en ese borde la deja como estaba, y con el teclado usa ← y →. «Por defecto», arriba en el panel, vuelve a las columnas, al orden y a los anchos de siempre. Todo se guarda solo, por usuario y por tabla: al volver sigues viendo la tabla como la dejaste.",
        ],
      },
      {
        id: "acciones",
        title: "3. Acciones",
        paragraphs: [],
        bullets: [
          "«Nueva» crea una prevalidación de persona natural: se envía un enlace de captura al correo indicado y el resultado queda disponible para trámites posteriores.",
          "Abre una fila para ver el detalle en un panel lateral (drawer): proceso ante el proveedor, reintentos y línea de tiempo del registro.",
          "La campana «Ver alertas de validación» se pone en rojo y muestra un número cuando hay algo por atender. Al abrirla, las incidencias van en pestañas según su tipo: «Por revisar», «Rechazadas», «Error de envío», «Enlaces vencidos» y «Sin procesar» (validaciones sin respuesta del proveedor, con opción de reintentar una por una o todas). Solo aparecen las pestañas que tienen casos, y «Ver» abre el detalle de la persona. Los enlaces vencidos no suman al número de la campana.",
          "En el detalle de una identidad aprobada, un círculo muestra cuántos días de vigencia le quedan. En la tabla, cuando faltan 7 días o menos la columna Vigencia dice «Por vencer».",
          "Cada persona tiene un solo enlace a la vez dentro de tu compañía. Si está en validación manual (esperando fotos, en revisión o rechazada con motivo), no se crea otro: hay que continuar con ese. Si el correo estaba mal, corrígelo como explica «Corregir nombre o correo»: sale un enlace nuevo de esa misma validación. El mandatario se cuenta aparte.",
          "«Vencer» (solo Super Admin de FLIT, en el menú «Acciones» de una validación aprobada y vigente): termina la vigencia en ese momento para que la persona repita la validación. En el mismo paso se le envía un enlace nuevo por correo. El certificado anterior se conserva en el historial.",
        ],
        callouts: [
          {
            variant: "info",
            text: "Una validación aprobada tiene vigencia. Al acercarse la fecha, el sistema la marca; una validación vencida no sirve para firmar de nuevo y hay que repetirla. Los trámites que conservan la firma no cambian. Si un trámite no la conserva verás «Identidad vencida»; el enlace nuevo no se envía solo: quien tiene el permiso «Reenviar validación de identidad» usa «Reenviar validación».",
          },
          {
            variant: "warning",
            title: "Qué pasa al vencer una identidad",
            text: "Los trámites en borrador que usaban esa identidad quedan sin firmar para esa persona: hasta que apruebe la validación nueva no se pueden radicar, salvo la matrícula inicial radicada directamente ante el organismo que todavía no tiene placa. Los trámites que ya salieron de borrador conservan la firma con la que salieron. Si ningún trámite en borrador la necesita, se vence sin enviar enlace y el aviso lo dice. Si tu compañía necesita vencer una identidad, pídeselo al equipo FLIT.",
          },
        ],
      },
      {
        id: "corregir-datos",
        title: "4. Corregir nombre o correo",
        paragraphs: [
          "Dónde se corrige depende de si la validación tiene trámite. Lo puede hacer el gestor o el Super Admin; desde este módulo hace falta que tu rol pueda gestionar validaciones.",
        ],
        bullets: [
          "Con trámite: se corrige desde el trámite. En este módulo, «Editar» solo muestra el aviso «Los datos se corrigen desde el trámite», con el enlace a cada trámite de esa persona. Allí la lista muestra número, tipo y estado; en «Ver proceso» está en «Trámites asociados», cerrado: púlsalo para abrirlo. Sale primero el de este enlace, marcado, y luego los que todavía se pueden corregir. Con más de 15 puedes buscar por número. Ábrelo, ve al paso de las partes, cambia el dato de esa persona y guarda.",
          "Sin trámite (prevalidación): usa «Acciones» → «Editar». Puedes cambiar el nombre y el correo; el tipo y número de documento no se cambian.",
          "Si cambias el correo de una validación manual que espera las fotos (o de una rechazada con motivo que sigue esperándolas), sale un enlace nuevo al correo corregido y el anterior deja de funcionar. Antes de guardar te lo avisa.",
          "Con varios propietarios, cada uno tiene su propio correo: revisa que estés en la pestaña de la persona correcta antes de guardar.",
        ],
        callouts: [
          {
            variant: "warning",
            text: "Si aparece que el correo no salió, el enlace anterior ya no sirve: verifica el correo y vuelve a enviarlo. Si el trámite ya no se puede editar, hay que devolverlo a subsanación. Una validación aprobada o pendiente de revisión no admite cambiar el correo.",
          },
        ],
      },
      {
        id: "historial",
        title: "5. Leer el historial de la validación",
        paragraphs: [
          "Al abrir una fila se ve el detalle de la persona. Arriba dice qué pasa y qué hacer; debajo están los datos, el número de Verify, las fotos si ya se aprobó y, al final, el tracking: lo que pasó, del evento más reciente al más antiguo. Si la persona tiene varias validaciones, eliges cuál ver en «Validación».",
        ],
        bullets: [
          "«Identidad aprobada» (en verde) o «Identidad rechazada» (en rojo) es el resultado real. Un rechazo nunca se presenta como una validación completada.",
          "«Intento rechazado» (en naranja) es un intento fallido que todavía no es definitivo: la persona puede volver a intentarlo con el mismo enlace.",
          "Si hay rechazo, verás el motivo destacado y debajo una acción sugerida, por ejemplo «Pide alejar la cámara y encuadrar el rostro completo». Si no hay una acción específica, el panel sugiere enviar un enlace nuevo.",
          "Junto a la hora de cada resultado se indica cuánto tiempo pasó desde el envío o reenvío anterior, por ejemplo «20 minutos después del envío anterior».",
          "«Pidió una nueva validación» indica que la persona misma solicitó empezar de nuevo; aparece separado de los reenvíos que hace un usuario.",
          "Bajo el estado, «1 / 3 intentos» cuenta los intentos de la persona con el enlace vigente y se mueve en cada intento. La columna Rondas es el cupo de esa persona en la compañía (las validaciones no aprobadas, no solo el enlace de esta fila). Si ya está en el máximo, no sale otro enlace.",
          "Al reenviar, el aviso «Validación reenviada» muestra «Rondas: N de M» con el mismo número de esa columna.",
          "Cuando se agotan los intentos, la persona recibe un correo de FLIT. Si queda otra ronda, el correo trae el enlace nuevo. Si no queda, el correo lo dice y no adjunta enlace.",
          "Cuando se agotan los intentos de una ronda, el historial lo muestra una sola vez como «Identidad rechazada», con su motivo. Si ya salió el enlace nuevo, ese rechazo queda antes del reenvío y la acción dice que el enlace ya se envió. El aviso tardío de ese mismo cierre no aparece encima como otro rechazo ni como «Intento rechazado».",
          "El historial muestra los últimos 5 hitos; con «Ver los N anteriores» despliegas el resto. «Descargar PDF», en el tracking, guarda el historial completo.",
          "«Actualizar estado», arriba del detalle, vuelve a consultar la validación y refresca el historial. Si no se pudo cargar, pulsa «Reintentar».",
        ],
        callouts: [
          {
            variant: "info",
            text: "El equipo FLIT (Super Admin) ve además quién reenvió cada enlace («Reenviado por …»). Los reenvíos hechos antes de esta mejora no guardaron el autor, así que aparecen sin nombre.",
          },
        ],
      },
      {
        id: "red",
        title: "6. Si tu compañía es cabeza de red",
        paragraphs: [
          "Con el selector de alcance en «Toda la red» o sobre un cliente puntual, ves también las validaciones de tus hijas: esas filas quedan en solo lectura (puedes abrir el detalle, pero no reenviar, editar ni reintentar desde ahí). Crear una prevalidación nueva solo aplica sobre tu propia compañía.",
        ],
      },
    ],
  },
  {
    slug: "1-gestor/9-historial-placa",
    title: "Historial por placa",
    audience: "Gestor",
    sectionId: "gestor",
    keywords: [
      "historial por placa",
      "historial",
      "placa",
      "que le ha pasado a esta placa",
      "tramites de una placa",
      "cronologico",
    ],
    summary: "Todos los trámites que ha tenido una placa dentro de FLIT, en orden cronológico.",
    blocks: [
      {
        id: "que-es",
        title: "1. Para qué sirve",
        paragraphs: [
          "Responde «qué le ha pasado a esta placa dentro de FLIT»: escribe la placa y obtienes la lista de sus trámites, del más reciente al más antiguo, con tipo, estado, fechas, gestor, organismo, comprador y vendedor.",
          "Para tu compañía ves solo tus trámites; el Super Admin ve la placa en todas las compañías.",
        ],
        media: [
          {
            kind: "image",
            src: "/manual/screenshots/historial-placa.png",
            alt: "Módulo Historial por placa con el campo de consulta y el estado inicial esperando una placa",
            caption: "Historial por placa: escribe la placa y consulta toda su vida en FLIT.",
          },
        ],
      },
      {
        id: "como-llegar",
        title: "2. Cómo llegar",
        paragraphs: [],
        bullets: [
          "Dock → Trámites → «Historial por placa» (si tu rol tiene el módulo).",
          "Desde una fila del listado de trámites: menú de acciones → «Ver historial de la placa».",
          "Desde DR. FLIT: tras buscar por placa, pulsa «Ver historial completo de la placa».",
        ],
        callouts: [
          {
            variant: "tip",
            text: "Una placa sin trámites no es un error: la vista muestra un estado vacío con la placa consultada.",
          },
        ],
      },
    ],
  },
  {
    slug: "1-gestor/10-revocatorias",
    title: "Solicitar la revocatoria de un trámite aprobado",
    audience: "Gestor",
    sectionId: "gestor",
    keywords: [
      "revocatoria",
      "revocatorias",
      "revocar",
      "solicitar revocatoria",
      "ventana de revocatoria",
      "revocado",
      "aprobado",
      "soporte pdf",
    ],
    summary:
      "Quién puede pedir la revocatoria de un trámite aprobado, con qué condiciones, cómo se solicita y cómo se sigue.",
    blocks: [
      {
        id: "quien",
        title: "1. Quién y cuándo",
        paragraphs: [
          "Solo el Administrador de la compañía puede solicitar la revocatoria (el operador ve el botón pero no puede accionarlo). El trámite debe estar Aprobado, haber sido creado en FLIT y estar dentro de la ventana de revocatoria que configura cada organismo; vencida la ventana, el botón se deshabilita con ese motivo.",
        ],
      },
      {
        id: "como",
        title: "2. Cómo solicitarla",
        paragraphs: [],
        bullets: [
          "En el detalle del trámite pulsa «Solicitar revocatoria».",
          "Paso 1: lee la advertencia. La solicitud no se puede retirar una vez enviada.",
          "Paso 2: explica el motivo, adjunta el documento de soporte en PDF y confirma las dos casillas (información correcta; entiendo que no se puede retirar).",
          "«Enviar solicitud». El trámite sigue Aprobado, pero recibe el distintivo «Revocatoria solicitada».",
        ],
        callouts: [
          {
            variant: "warning",
            text: "Esta acción no tiene reversa. Si el organismo la aprueba, el trámite pasa a Revocado: se liberan placa y VIN y la documentación queda histórica.",
          },
        ],
        media: [
          {
            kind: "diagram",
            id: "flujo-revocatoria",
            alt: "Diagrama del flujo de una revocatoria: la compañía la solicita con motivo, el organismo decide, y el trámite queda Revocado con placa liberada o sigue Aprobado si la rechazan",
            caption: "La revocatoria de punta a punta: de la solicitud a la decisión del organismo.",
          },
        ],
      },
      {
        id: "seguimiento",
        title: "3. Seguimiento",
        paragraphs: [
          "El sub-estado se ve como badge en el listado y el detalle: Revocatoria solicitada → Revocatoria en revisión → Revocatoria aprobada o rechazada. Cada hito envía correo a la compañía.",
          "La vista «Revocatorias» agrupa todos los trámites de tu compañía con solicitud en cualquier sub-estado, con filtros por fecha, organismo y estado. Hoy se abre escribiendo la dirección /tramites/revocatorias directamente en el navegador; el listado de Trámites todavía no tiene un botón que te lleve ahí.",
        ],
      },
      {
        id: "despues",
        title: "4. Qué pasa después de enviarla",
        paragraphs: [
          "La solicitud queda «En revisión» hasta que el organismo de tránsito la decide desde su propia bandeja: no hay una fecha fija de respuesta, depende de cada organismo.",
        ],
        bullets: [
          "Si el organismo la aprueba: el trámite pasa a Revocado, se liberan la placa y el VIN para un trámite nuevo, y toda la documentación queda histórica (consultable, pero ya no editable).",
          "Si el organismo la rechaza: el trámite vuelve a Aprobado tal como estaba; el motivo del rechazo queda visible en el detalle.",
        ],
      },
    ],
  },
  {
    slug: "1-gestor/11-reportes",
    title: "Reportes y analíticas",
    audience: "Gestor",
    sectionId: "gestor",
    keywords: [
      "reportes",
      "analiticas",
      "reportes detallados",
      "indicadores",
      "kpi",
      "productividad",
      "consultas personalizadas",
      "firmado por todas las partes",
      "falta firmar",
      "exportar excel",
      "tiempos",
      "organismo",
      "programacion",
      "programaciones",
      "alertas",
      "informes programados",
      "historial de alertas",
    ],
    summary: "Qué responde cada pestaña de Reportes y cómo programar informes y alertas.",
    blocks: [
      {
        id: "reportes",
        title: "1. Reportes y Analíticas",
        paragraphs: [
          "Píldora «Reportes» del dock. Elige el rango de fechas y navega por pestañas; cada una aparece solo si tu rol tiene el permiso correspondiente (algunas compañías no habilitan todas):",
        ],
        bullets: [
          "Resumen general: volumen por familia (Matrículas, Traspasos, Otros) y tiempos: el de tu equipo (creación → entrega) y el del organismo (entrega → decisión).",
          "Operación / Trámites: trámites creados por mes y categoría, y embudo de estados.",
          "Reportes Detallados: tus trámites uno por uno, en una grilla que puedes filtrar y exportar (ver la sección 3).",
          "Organismo de Tránsito: entregados por organismo y por tipo de trámite.",
          "Uso del aplicativo: actividad de los usuarios en la plataforma.",
          "Productividad: rendimiento por gestor.",
          "Consultas personalizadas: arma tu propio cruce con la gramática de Consultas (campo, operador, valores) y guárdalo.",
        ],
        callouts: [
          {
            variant: "info",
            text: "Si no ves ninguna pestaña, pide a tu Administrador que te asigne acceso a alguna de Reportes.",
          },
        ],
        media: [
          {
            kind: "image",
            src: "/manual/screenshots/reportes.png",
            alt: "Módulo Reportes de FLIT con sus pestañas y el rango de fechas seleccionado",
            caption: "Reportes: cada pestaña responde una pregunta distinta del negocio.",
          },
        ],
      },
      {
        id: "programacion",
        title: "2. Programación y alertas",
        paragraphs: [
          "El botón «Programación y alertas» (visible con el permiso correspondiente) abre un panel con dos secciones:",
        ],
        bullets: [
          "Informes programados: elige un tipo de reporte, la frecuencia (diaria, semanal o mensual), el formato (Excel o PDF) y hasta 10 correos destinatarios; el sistema te lo envía automáticamente.",
          "Alertas: define una condición sobre un indicador (por ejemplo, tasa de rechazo o trámites atascados) y un umbral; cuando se cruza, se notifica a los correos que configures. La misma sección guarda el historial de disparos anteriores.",
        ],
      },
      {
        id: "detallados",
        title: "3. Pestaña Reportes Detallados",
        paragraphs: [
          "«Reportes Detallados» es una pestaña de Reportes, justo después de «Operación / Trámites». Sirve para segmentar trámite a trámite por persona, transformación, leasing u organismo. Consulta el artículo «Reportes Detallados» para el detalle.",
          "Esta pestaña trae sus propios filtros y su propio botón de descarga: mientras la tienes abierta, los filtros generales de Reportes se ocultan para que no haya dos juegos de filtros en pantalla.",
        ],
      },
      {
        id: "alcance",
        title: "4. Alcance y exportación",
        paragraphs: [
          "Los reportes miran tu compañía. Si eres Administrador de una cabeza de red (concesión o marca blanca) y eliges «Toda la red» o un cliente en el selector de alcance, la analítica cambia con él; algunas exportaciones están disponibles solo para la compañía propia.",
          "Toda exportación a Excel usa el mismo formato de fecha de la interfaz (DD/MM/YYYY HH:mm, hora de Colombia).",
        ],
      },
      {
        id: "consultas-firma",
        title: "5. Consultas personalizadas: saber quién falta por firmar",
        paragraphs: [
          "En la pestaña «Consultas personalizadas» ves, trámite por trámite, quién ya firmó y quién falta. La columna «Firmas» muestra el resumen «N de M»: cuántas partes que deben firmar ya firmaron, de cuántas en total.",
        ],
        bullets: [
          "Paso 1. Pulsa «+ Filtro», busca el grupo «Personas» y elige «Firmas».",
          "Paso 2. Elige «Completas» para ver los trámites en los que todas las partes ya firmaron, «Faltan firmas» para ver los que tienen al menos una parte pendiente, o «Sin partes que firmen» para los que no tienen a nadie que deba firmar. Pulsa «Aplicar»; la tabla y el contador cambian.",
          "Paso 3. Sin filtro, la columna «Firmas» muestra el resumen del trámite («2 de 3 · Faltan firmas») y, debajo, una línea por persona con su estado: Firmó, Pendiente, Rechazada, Expirada o Sin validar. Si el trámite no tiene partes que deban firmar, dice «Sin partes que firmen».",
          "Paso 4. Para ver cada parte en su propia columna, abre el selector de columnas y activa «Firma comprador» y «Firma vendedor».",
          "Paso 5. Pulsa «Guardar consulta» para reutilizarla. Al reabrirla conserva el filtro y las columnas que dejaste visibles.",
          "Paso 6. Pulsa «Exportar a Excel»: el archivo trae las mismas columnas y los mismos valores que ves en la tabla.",
        ],
        callouts: [
          {
            variant: "info",
            text: "Las columnas de firma se calculan al ejecutar la consulta. Si una consulta no las trae, la celda muestra «—». Las consultas guardadas antes de este cambio funcionan igual que siempre; puedes agregarles la columna «Firmas» después.",
          },
        ],
      },
    ],
  },
  {
    slug: "1-gestor/12-usuarios",
    title: "Usuarios de la compañía",
    audience: "Gestor",
    sectionId: "gestor",
    keywords: [
      "corregir rol invitación",
      "invitación pendiente rol",
      "usuarios",
      "invitar usuario",
      "invitacion",
      "perfil",
      "roles",
      "restablecer contrasena",
      "reenviar invitacion",
      "eliminar usuario",
      "acceso",
      "roles y permisos",
      "clientes ict",
      "suspender",
      "desactivar",
      "bloquear",
      "permisos por modulo",
      "permisos individuales",
      "fuera de tu tope",
      "auditoria de permisos",
      "filtrar usuarios",
      "buscar usuario",
    ],
    summary: "Las pestañas del módulo Usuarios, cómo invitar y gestionar personas, y qué es Clientes ICT.",
    blocks: [
      {
        id: "pestanas",
        title: "1. Las pestañas del módulo",
        paragraphs: [
          "Píldora «Usuarios» del dock (visible para el Administrador de la compañía). Según tu perfil y permisos verás hasta tres pestañas:",
        ],
        bullets: [
          "Usuarios: invitar, editar y gestionar el acceso de las personas de tu compañía. Para encontrar a alguien usa el buscador, los selectores de perfil, rol y estado, o el embudo del encabezado de cada columna (Nombre, Correo, Perfil, Rol, Estado, Fecha); ver «Tablas: cómo leerlas y moverte entre páginas».",
          "Roles y permisos: crea y edita los roles de tu compañía y consulta los roles de FLIT. Solo la ve el Administrador de la compañía.",
          "Clientes ICT: solo si tu compañía integra con terceros y tienes el permiso correspondiente (ver bloque 7).",
        ],
        media: [
          {
            kind: "image",
            src: "/manual/screenshots/usuarios.png",
            alt: "Módulo Usuarios de FLIT con la lista del equipo, sus roles, estado y acciones",
            caption: "Usuarios: el acceso de tu equipo, con invitación y gestión por fila.",
          },
        ],
      },
      {
        id: "invitar",
        title: "2. Invitar un usuario",
        paragraphs: [
          "En la pestaña Usuarios, «Invitar usuario»: nombre, correo, perfil y roles que aplican a tu compañía. La persona recibe un enlace de activación por correo; hasta que lo use, la fila queda en «Onboarding» y puedes reenviar o cancelar la invitación.",
          "Si invitaste a alguien con el rol equivocado, en «Acciones» de su fila pendiente elige «Corregir rol», marca el rol correcto y guarda. La invitación sigue pendiente y el correo que ya le llegó sigue sirviendo: no hace falta reenviarlo.",
        ],
      },
      {
        id: "gestionar",
        title: "3. Gestionar usuarios existentes",
        paragraphs: [
          "Como Administrador de la compañía puedes editar, restablecer contraseña, y suspender o desactivar un usuario. Eliminar un usuario de forma definitiva (y restaurarlo desde Eliminados) es exclusivo del equipo FLIT. Todas estas acciones están en el botón «Acciones» de la fila del usuario: ábrelo y elige la que necesitas.",
        ],
        bullets: [
          "Editar: cambia nombre, perfil o roles. Al cambiar el rol de una persona que tiene permisos individuales de ese producto, el sistema te avisa antes, por ejemplo «Este usuario tiene 3 permisos individuales de este producto que se eliminarán al cambiar su rol. Los de otros productos se conservan.»: el rol solo cambia si confirmas con «Cambiar rol»; con «Mantener rol actual» no cambia nada. Si no tiene permisos individuales de ese producto, el cambio es directo y no aparece aviso. Quien es Administrador de Compañía también administra Trámites: el rol de administrador de trámites va con el de la compañía mientras los roles no se asignen por producto.",
          "Restablecer contraseña: envía instrucciones de cambio al correo del usuario.",
          "Suspender: bloquea el acceso temporalmente; puedes reactivarlo cuando corresponda.",
          "Desactivar: bloquea el acceso de forma indefinida.",
          "Último ingreso: te dice quién no ha vuelto a entrar.",
          "En la tabla, «Perfil» dice a qué tipo de cuenta pertenece la persona (Gestor, OT o FLIT) y «Rol» qué puede hacer. El administrador se distingue con «Gestor · Admin» (u «OT · Admin» en un organismo); «Fecha» es el día en que se creó el usuario.",
        ],
      },
      {
        id: "permisos-modulo",
        title: "4. Permisos por módulo de una persona",
        paragraphs: [
          "Además del rol, puedes ajustar los permisos de una persona de tu compañía sin cambiarle el rol. En la fila del usuario abre «Acciones» y elige «Permisos por módulo»: verás cada módulo y cada acción con su origen: «Heredado del rol» (lo que dicta su rol), «Individual» (un permiso que se le dio o quitó solo a esa persona) o «Parcial» (un módulo con acciones de ambos orígenes).",
        ],
        bullets: [
          "1. En la fila de la persona abre «Acciones» y elige «Permisos por módulo». La ficha es una sola lista: primero «Módulos» y después «Tipos de servicio».",
          "2. Activa o desactiva una acción con su interruptor, o usa «Habilitar módulo» y «Denegar módulo» para todo el módulo a la vez.",
          "3. «Volver al rol» deja el permiso como lo dicta el rol. Cada permiso individual dice quién lo otorgó y cuándo.",
          "4. En «Tipos de servicio», «Trámites: Matrículas», «Traspasos» y «Otros trámites» tienen cada uno «Ver» y «Crear»: «Crear» solo se habilita si «Ver» está habilitado y, al apagar «Ver», también se apaga «Crear».",
          "«Reenviar validación de identidad» (módulo de gestión avanzada de trámites) lo puedes dar a cualquier persona o rol de tu compañía: con él ve la opción «Reenviar validación» en las tres rayas del trámite, corrige el correo y vuelve a enviar el enlace por correo. Las demás acciones avanzadas (cambiar estado, anular, consolidado, reasignar gestor) siguen siendo del Super Admin. La persona ve el permiso al volver a ingresar.",
        ],
        callouts: [
          {
            variant: "info",
            text: "Los permisos de otro administrador, y los tuyos, solo se pueden ver: la pantalla aparece en solo lectura con el aviso «Solo el Super Admin puede modificar los permisos de un administrador.». Si la persona no tiene rol de administrador, los controles están habilitados.",
          },
          {
            variant: "warning",
            text: "Solo puedes dar permisos que tú mismo tienes (tu tope). Lo que queda fuera de tu tope aparece deshabilitado, y «Habilitar módulo» solo aplica las acciones que sí están dentro de tu tope. Si una persona ya tiene un permiso que otro administrador le dio y que está fuera de tu tope, verás la etiqueta «Fuera de tu tope»: puedes quitarlo, pero no volver a otorgarlo.",
          },
        ],
      },
      {
        id: "auditoria-permisos",
        title: "5. Auditoría de permisos",
        paragraphs: [
          "La pestaña «Auditoría de permisos» del módulo Usuarios lista cada cambio de permisos individuales hecho en tu compañía: fecha y hora (DD/MM/AAAA HH:mm), el administrador que lo hizo, la persona afectada, el permiso, la acción (otorgó, denegó, volvió al rol) y el valor antes y después. Los intentos rechazados quedan registrados con su motivo.",
          "Solo ves los registros de las personas de tu compañía. Puedes filtrar por usuario y por administrador (no hay filtro de compañía, porque siempre es la tuya) y la lista se pagina con «Filas por página». Si ningún registro coincide con los filtros, la tabla te lo avisa. Si el servicio no responde, verás un aviso de error con el botón «Reintentar».",
        ],
      },
      {
        id: "roles",
        title: "6. Roles y permisos",
        paragraphs: [
          "Esta pestaña es solo del Administrador de la compañía. Aquí ves los roles que puedes asignar a tu equipo: los tuyos, marcados como «Propio», y los de FLIT, marcados como «FLIT · solo lectura». Los roles de FLIT se pueden asignar, pero no cambiar. Los usuarios con otros roles no ven la pestaña, aunque siguen pudiendo elegir un rol al invitar o editar a una persona.",
          "La tabla muestra el nombre, el tipo, la cantidad de permisos y las acciones de cada rol. Un rol se identifica por su nombre: no tienes que escribir ningún código, la plataforma asigna uno interno por debajo. Al crear o editar un rol, cada módulo y cada permiso aparecen con su nombre, igual que en el resto de la plataforma.",
        ],
        bullets: [
          "1. Pulsa «Nuevo rol». El editor es una sola lista: «Datos del rol», «Módulos» y «Tipos de servicio».",
          "2. En «Datos del rol» escribe el nombre y, si quieres, una descripción.",
          "3. En «Módulos» y «Tipos de servicio» marca los permisos del rol. La lista solo muestra los que tú tienes y que están habilitados para tu compañía; los permisos de plataforma (como los banners) no se pueden dar. En «Trámites: Matrículas», «Traspasos» y «Otros trámites» cada tipo de servicio tiene «Ver» y «Crear»: «Crear» solo se habilita si «Ver» está marcado y, al quitar «Ver», también se quita «Crear».",
          "4. Pulsa «Crear rol»: guarda todo. Si falta el nombre, ves el aviso debajo del campo y el cursor queda allí. Para cambiarlo o quitarlo después (nombre, descripción o permisos, que se guardan juntos), abre «Acciones» en su fila y elige «Editar» o «Eliminar»; en un rol de FLIT, «Ver permisos».",
        ],
        callouts: [
          {
            variant: "warning",
            text: "Un rol que ya tiene usuarios no se puede eliminar: primero cambia a esas personas de rol. Si intentas dar un permiso que no tienes, el sistema te avisa y no guarda el cambio.",
          },
        ],
      },
      {
        id: "ict",
        title: "7. Clientes ICT (si tu compañía integra con terceros)",
        paragraphs: [
          "Son credenciales que usan integraciones externas para registrar pre-trámites en tu nombre. Cada cliente tiene un usuario y un secreto que el sistema genera y muestra una sola vez (no se puede recuperar después); si lo pierdes, usa «Regenerar secreto».",
        ],
      },
    ],
  },
  {
    slug: "1-gestor/13-carga-masiva",
    title: "Carga masiva de trámites",
    audience: "Gestor",
    sectionId: "gestor",
    keywords: [
      "carga masiva",
      "excel",
      "plantilla",
      "lote",
      "lotes",
      "subir archivo",
      "crear varios tramites",
      "borradores",
      "resultado por fila",
      "creacion bloqueada",
    ],
    summary: "Cómo crear varios trámites a la vez desde un Excel, leer el resultado y corregir errores.",
    blocks: [
      {
        id: "donde",
        title: "1. Dónde está",
        paragraphs: [
          "En Trámites, a la derecha de la barra, abre el botón «Acciones ▾» y elige «Carga masiva». Se abre un modal con dos pestañas: «Cargar archivo» y «Resultados» (para ver en qué quedó un lote que subiste antes).",
        ],
        callouts: [
          {
            variant: "warning",
            text: "El botón aparece deshabilitado con el motivo «La compañía tiene bloqueada la creación de trámites» si tu Administrador bloqueó la creación de trámites para la compañía. Mientras eso siga así, tampoco podrás crear trámites uno por uno.",
          },
        ],
      },
      {
        id: "plantilla",
        title: "2. Descarga la plantilla",
        paragraphs: [],
        bullets: [
          "Elige el tipo de trámite (Matrícula o Traspaso, según lo que ofrezca tu compañía) y pulsa «Descargar plantilla».",
          "El Excel trae una hoja de instrucciones y listas desplegables para los campos que las necesitan.",
          "No cambies ni muevas las columnas de la primera fila: son las que el sistema usa para validar el archivo al subirlo.",
          "Puedes cargar hasta el máximo de filas por archivo que indica el propio modal.",
        ],
      },
      {
        id: "subir",
        title: "3. Diligencia y sube el archivo",
        paragraphs: [
          "Completa una fila por trámite con los datos de vehículo y actores, y guarda el archivo en formato .xlsx (no cambies la extensión).",
          "Selecciona el archivo y pulsa «Procesar archivo». No necesitas esperar en la pantalla: el sistema encola el lote y lo procesa en segundo plano, fila por fila (cada fila hace sus propias consultas, así que un lote grande tarda). Puedes cerrar la ventana y seguir trabajando; el resultado completo aparece luego en la pestaña Resultados.",
        ],
        media: [
          {
            kind: "diagram",
            id: "flujo-carga-masiva",
            alt: "Diagrama del flujo de carga masiva: descargar plantilla, diligenciar, subir, revisar el resultado por fila y corregir solo las filas con error",
            caption: "El ciclo de la carga masiva: plantilla, lote, resultado y corrección.",
          },
        ],
      },
      {
        id: "resultados",
        title: "4. Resultado por fila y cómo corregir",
        paragraphs: [
          "En la pestaña Resultados eliges el lote (por tipo, fecha y nombre de archivo) y ves, mientras el lote sigue en proceso, cuántas filas van completadas del total.",
          "Cuando termina, verás el conteo de creados y no creados, y una tabla con cada fila: el vehículo (placa o VIN), el resultado y, si no se creó, el motivo exacto (por ejemplo: datos de contacto incompletos, vehículo no encontrado en el RUNT, porcentajes de propiedad que no suman 100, o ya existe un trámite en proceso para ese vehículo en tu empresa).",
          "Cada fila creada te lleva directo al trámite (Borrador) con un clic; ya puedes seguirlo desde ahí. Las filas con error no crean nada: corrige el dato en tu Excel y vuelve a cargar solo esas filas en un lote nuevo.",
        ],
      },
      {
        id: "casos",
        title: "5. Casos frecuentes",
        paragraphs: [],
        bullets: [
          "Subiste un archivo con otra extensión (por ejemplo .xls o .csv): el sistema no lo acepta; guárdalo de nuevo como .xlsx.",
          "Cambiaste el orden o el nombre de una columna: el archivo puede fallar por completo al subirlo. Descarga la plantilla otra vez y copia tus datos ahí.",
          "Una fila de traspaso trae varios actores y el motivo dice a cuál de ellos le falta el dato (el detalle entre paréntesis identifica el documento de la persona).",
          "El lote lleva mucho tiempo «en proceso»: no hace falta quedarte esperando; cierra la ventana y vuelve más tarde a la pestaña Resultados.",
        ],
      },
    ],
  },
  {
    slug: "1-gestor/14-reportes-detallados",
    title: "Reportes Detallados",
    audience: "Gestor",
    sectionId: "gestor",
    keywords: [
      "reportes detallados",
      "segmentacion",
      "persona",
      "transformacion",
      "leasing",
      "organismo",
      "exportar",
      "grilla",
      "consulta detallada",
      "canal",
      "persona natural",
      "integracion",
      "todas las companias",
    ],
    summary: "Qué es la pestaña Reportes Detallados, cuándo usarla frente a las demás pestañas, cómo entrar y cómo ver de qué canal salió cada trámite.",
    blocks: [
      {
        id: "que-es",
        title: "1. Qué es",
        paragraphs: [
          "Reportes Detallados es una pestaña del módulo Reportes para consultar tus trámites uno por uno, en una grilla filtrable y exportable, en vez de ver solo totales agregados.",
          "Puedes segmentar por persona (documento o nombre), tipo y categoría de trámite, estado, radicado, organismo de tránsito, si el trámite tiene una transformación (por ejemplo, cambio de características del vehículo) y si es un trámite de leasing. Por defecto muestra los últimos 30 días.",
        ],
        callouts: [
          {
            variant: "info",
            text: "Arriba de la grilla hay indicadores de cabecera con los totales del filtro aplicado.",
          },
        ],
      },
      {
        id: "cuando-usar",
        title: "2. Cuándo usarla frente a las demás pestañas",
        paragraphs: [],
        bullets: [
          "Usa las demás pestañas de Reportes cuando necesites tendencias, volúmenes y tiempos agregados (por mes, por organismo, por gestor).",
          "Usa Reportes Detallados cuando necesites identificar trámites puntuales que cumplen una condición específica (por ejemplo, todos los trámites de leasing con transformación pendientes en un organismo) para exportarlos y trabajarlos fila por fila.",
        ],
      },
      {
        id: "entrar",
        title: "3. Cómo entrar",
        paragraphs: [
          "Si eres Administrador de una cabeza de red, el selector de alcance de la pestaña es el mismo de Trámites: te deja consultar «Toda la red» o un cliente puntual.",
        ],
        bullets: [
          "Paso 1: abre «Reportes» desde el dock.",
          "Paso 2: elige la pestaña «Reportes Detallados». Solo aparece si tu rol tiene el permiso correspondiente.",
          "Paso 3: ajusta los filtros de la pestaña y pulsa Buscar.",
        ],
      },
      {
        id: "canal",
        title: "4. De qué canal salió cada trámite",
        paragraphs: [
          "La columna Canal dice por dónde entró cada trámite. La pone el sistema al crearlo y no se puede cambiar.",
          "Los trámites antiguos que no tienen este dato aparecen como Trámites.",
        ],
        bullets: [
          "Trámites: lo creó un gestor en el producto Trámites.",
          "Persona Natural Web: llegó del portal Persona Natural.",
          "Persona Natural OT: llegó del punto de atención de un organismo de tránsito. La fila muestra además cuál organismo.",
          "Integración: llegó por la integración con terceros.",
          "Aplicación: reservado para más adelante; por ahora no trae trámites.",
          "Para filtrar, elige el canal en el selector Canal y pulsa Buscar. Si eliges Persona Natural OT aparece «OT del punto», para ver solo los de un organismo.",
          "«OT del punto» es distinto del filtro «Organismo de tránsito», que busca por el organismo del trámite.",
          "Si no hay resultados verás «No hay trámites con ese canal.».",
          "Cada compañía ve solo sus trámites. El Super Admin puede elegir «Todas las compañías» para comparar los canales entre empresas; la tabla muestra entonces la compañía de cada fila.",
        ],
      },
      {
        id: "consejos",
        title: "5. Consejos",
        paragraphs: [],
        bullets: [
          "Acota primero el rango de fechas: la grilla puede crecer rápido si tu compañía maneja mucho volumen.",
          "Exporta a Excel cuando necesites compartir el detalle fuera de la plataforma; usa el mismo permiso de exportación que el resto de reportes.",
          "Si buscas una persona puntual, el filtro por documento es más preciso que el de nombre.",
        ],
      },
    ],
  },
  {
    slug: "1-gestor/15-cargar-documentos-varios-tramites",
    title: "Cargar documentos de varios trámites a la vez",
    audience: "Gestor",
    sectionId: "gestor",
    keywords: [
      "cargar documentos",
      "cargar documentos varios tramites",
      "carga masiva de documentos",
      "documentos de varios tramites",
      "varios tramites",
      "subir documentos",
      "zip",
      "zip con plantilla",
      "plantilla zip",
      "analizar documentos",
      "revisa antes de cargar",
      "carga terminada",
      "ocr",
      "ya cargado",
      "reemplazar documento",
      "borradores",
      "subsanacion",
      "carpeta sin tramite",
      "tarjeta de carga",
      "super admin companias",
    ],
    summary:
      "Cómo cargar los documentos que les faltan a hasta 100 trámites en una sola operación: marcar, ver qué le falta a cada uno, subir archivos o un zip, revisar lo que FLIT entendió y confirmar.",
    blocks: [
      {
        id: "que-es",
        title: "1. Para qué sirve",
        paragraphs: [
          "Cuando tienes muchos borradores o trámites devueltos por el organismo (en subsanación) y a todos les faltan documentos, no tienes que abrirlos uno por uno. Marcas los trámites en el listado, pulsas «Cargar documentos», subes los archivos y FLIT los lee, los asigna a su trámite y te los muestra para que confirmes antes de adjuntarlos.",
          "Esto es aparte de la carga de documentos que haces dentro de un trámite, en el paso Requisitos del asistente, y de la carga masiva de trámites desde Excel: esas dos siguen funcionando igual que siempre.",
        ],
        callouts: [
          {
            variant: "info",
            title: "Quién puede usarlo",
            text: "Gestores, Administradores de compañía y Super Admin, en el listado de Trámites. Por ahora esta carga no está disponible en la bandeja del organismo de tránsito.",
          },
        ],
      },
      {
        id: "seleccionar",
        title: "2. Elige los trámites",
        paragraphs: [
          "En Trámites, activa la selección y marca con la casilla cada trámite al que quieres cargarle documentos. En la barra de selección aparece el botón «Cargar documentos».",
        ],
        bullets: [
          "Solo admiten carga los borradores y los trámites en subsanación. Si no marcaste ninguno de esos, el botón sale deshabilitado con el aviso «Solo se pueden cargar documentos en borradores y trámites en subsanación.».",
          "Si marcaste una mezcla, entran los que sí se pueden y la ventana te avisa cuántos quedaron fuera.",
          "El máximo es de 100 trámites por carga. Si marcaste más, entran los primeros 100 y la ventana te lo dice: carga el resto en otra tanda.",
          "Super Admin: la carga es de una compañía a la vez. Si marcaste trámites de varias compañías, el botón se deshabilita con «Elige una compañía: la carga es de una sola compañía a la vez.». Deja marcados solo los de una compañía; la ventana muestra cuál es.",
        ],
      },
      {
        id: "ventana",
        title: "3. La ventana «Cargar documentos»",
        paragraphs: [
          "La ventana se titula «Cargar documentos · N trámites» y tiene dos pestañas. Arriba te recuerda los formatos admitidos: PDF, JPG, PNG o WEBP, hasta 20 MB por archivo.",
        ],
        bullets: [
          "Pestaña «Por trámite»: una tabla con una fila por trámite y tres columnas: «Trámite», «Qué falta» y «Documentos». Los archivos pueden llamarse como quieras: FLIT reconoce cada documento por su nombre o leyéndolo, y antes de cargar lo revisas. Si el nombre dice qué es (por ejemplo, «soat.pdf»), va más rápido. Puedes quitar un archivo antes de enviarlo. Si un archivo no sirve (formato no admitido, vacío, de más de 20 MB o repetido) se avisa en esa fila y no se agrega.",
          "Columna «Trámite»: el ID (con un ojo para abrirlo), la placa en amarillo, el tipo de trámite y el chip de su estado.",
          "Columna «Qué falta»: los documentos obligatorios que le faltan salen como «Falta · Factura de Venta»; los opcionales, como «Opcional · Certificado de Aduana». Debajo, «✓ Ya tiene: …» lista lo que ya está cargado; si lo cargó FLITO, lleva un candado porque no se reemplaza. Si no le falta nada dice «✓ Completo · sin pendientes»; si solo le quedan opcionales, «✓ Completo · solo quedan opcionales».",
          "Columna «Documentos»: una zona «Suelta o elige archivos». Suelta ahí los archivos o pulsa «elige archivos». Si el trámite ya está completo, en su lugar ves el botón «Reemplazar un documento», que abre la zona por si quieres cambiar alguno.",
          "Desde 6 trámites, arriba de la tabla aparece un resumen para que veas de un vistazo cuántos están completos y cuántos les falta algo.",
          "Pestaña «Zip con plantilla»: pulsa «Descargar plantilla». Trae una carpeta por trámite, con el nombre «ID_placa» (si el trámite aún no tiene placa, «ID_SINPLACA»), y un archivo faltantes.txt con el nombre sugerido para cada documento. Pon cada archivo en la carpeta de su trámite, comprime todo en un zip y súbelo con «Subir zip». Lo que cuenta es el ID de la carpeta; la placa es solo una ayuda, y si cambias el ID el documento se asigna en la revisión. El zip puede pesar hasta lo que indica la ventana (por defecto 200 MB). Sirve cuando son muchos documentos.",
          "Un zip que no se puede abrir, que está vacío, que trae demasiados archivos o que pesa demasiado se rechaza con un mensaje que te dice qué hacer (por ejemplo, dividirlo en dos cargas). Un zip sin carpetas con un ID de trámite también se rechaza: usa las carpetas de la plantilla.",
          "Pulsa «Analizar documentos» cuando termines. Se habilita cuando hay al menos un archivo o un zip listo.",
          "Si ya tienes una carga en curso, la ventana avisa «Ya tienes una carga en curso» y te deja cancelarla para empezar de nuevo.",
        ],
        media: [
          {
            kind: "image",
            src: "/manual/screenshots/carga-documentos-ventana.png",
            alt: "Ventana Cargar documentos con la pestaña Por trámite: una tabla con las columnas Trámite, Qué falta y Documentos",
            caption: "La ventana «Cargar documentos»: qué falta en cada trámite y dónde soltar sus archivos.",
          },
          {
            kind: "image",
            src: "/manual/screenshots/carga-documentos-zip.png",
            alt: "Pestaña Zip con plantilla con los tres pasos: descargar la plantilla, poner cada archivo en su carpeta y subir el zip",
            caption: "La pestaña «Zip con plantilla».",
          },
        ],
      },
      {
        id: "seguimiento",
        title: "4. La tarjeta de seguimiento",
        paragraphs: [
          "Al pulsar «Analizar documentos» la ventana se cierra y FLIT empieza a leer tus archivos en segundo plano. No tienes que esperar: puedes seguir trabajando en cualquier pantalla. Una tarjeta flotante titulada «Carga de documentos» te muestra el avance («Analizando documentos…») y te avisa cuando está «Lista para revisar», con el resumen «N documentos · N trámites».",
        ],
        bullets: [
          "«Revisar»: abre la revisión cuando el análisis terminó.",
          "«Ver resultado»: abre el resultado cuando la carga ya se adjuntó.",
          "«Reintentar»: si el análisis falló («No pudimos terminar el análisis»), vuelve a intentarlo. También aparece si se perdió la conexión mientras se seguía el avance.",
          "«Descartar»: tira la carga; se pierde el análisis y no se adjunta nada. Pide confirmación.",
          "«Cerrar»: quita la tarjeta cuando ya no la necesitas.",
        ],
        callouts: [
          {
            variant: "warning",
            text: "Si la revisión lleva 7 días sin actividad caduca: «La revisión caducó por llevar 7 días sin actividad. Vuelve a cargar los documentos.».",
          },
        ],
        media: [
          {
            kind: "image",
            src: "/manual/screenshots/carga-documentos-tarjeta.png",
            alt: "Tarjeta flotante Carga de documentos con el aviso Lista para revisar y el botón Revisar",
            caption: "La tarjeta de seguimiento avisa cuando la revisión está lista.",
          },
        ],
      },
      {
        id: "revision",
        title: "5. «Revisa antes de cargar»",
        paragraphs: [
          "Es la ventana donde confirmas qué se adjunta. Nada se adjunta hasta que pulses «Cargar N documentos» (mientras no marques ninguno, el botón dice «Marca al menos un documento»). Cada trámite aparece en su grupo, con sus archivos. La cabecera del grupo dice «Falta: …» (solo con lo obligatorio que seguiría faltando), «Completo» (con lo que marcaste el trámite queda completo) o «Ya tiene todo lo obligatorio · estos documentos son extra» (o «este documento es extra» si es uno solo; el trámite ya no necesitaba nada). Arriba verás tres cifras: «Archivos», «Para cargar» y «Por revisar» (y, solo si hay, «Ya cargados», «Sin asignar», «Con error» y «Reemplazos»). En cada trámite, «Marcar todos» (o «Desmarcar todos») marca de una vez los archivos sin ninguna duda; no toca los «Ya tiene uno», los sin tipo o sin trámite ni los dudosos (por ejemplo «¿Tipo correcto?»): de esos el trámite dice «N por revisar uno a uno» y se marcan uno por uno. Si el nombre del archivo apunta a otro tipo distinto del elegido, la fila avisa «El nombre no coincide con el tipo elegido.» (solo es un aviso). Usa «Ver» para abrir el archivo y confirmar qué es antes de marcarlo. Cada archivo muestra una marca de estado (por ejemplo «OCR válido», «¿Tipo correcto?», «Sin asignar» o «No coincide») y su casilla. Cuando el archivo dice «OCR válido» ya no se repite el mensaje técnico de la lectura: si todo está bien, no hay nada más que leer.",
          "Lo dudoso viene desmarcado: tú decides si lo cargas. Se desmarca por defecto lo que la lectura (OCR) no confirma, un tipo de documento no válido para ese trámite, un archivo que trae varios documentos, lo «Sin asignar» y los archivos de la «Carpeta sin trámite».",
        ],
        bullets: [
          "«Sin asignar» y «Carpeta sin trámite»: archivos que FLIT no supo a qué trámite pertenecen. Elige con «Asignar a trámite…» el trámite (solo se ofrecen los que seleccionaste) y con «Elegir tipo…» de qué documento se trata; luego márcalo.",
          "Si la lectura OCR está apagada, la ventana lo dice y el tipo sale del nombre del archivo o del selector (marca «OCR apagado»). Si la lectura falló en un archivo, verás «OCR no disponible»: se carga sin validar y lo revisas tú.",
          "Documentos de prenda: si el trámite no tiene decidida la prenda, su documento no se adjunta, la casilla queda deshabilitada y se lee «No se adjunta; se completa en el trámite.». Complétalo en el trámite.",
          "Los cambios se guardan solos; verás «Guardando…» y «Cambios guardados.». Con «Cancelar carga» (y confirmación) descartas todo.",
        ],
        media: [
          {
            kind: "image",
            src: "/manual/screenshots/carga-documentos-revision.png",
            alt: "Ventana Revisa antes de cargar con los archivos agrupados por trámite, sus marcas de estado y casillas, y el botón Cargar documentos",
            caption: "La revisión: lo dudoso viene desmarcado y tú decides.",
          },
        ],
      },
      {
        id: "conflictos",
        title: "6. Lo que ya estaba cargado",
        paragraphs: [
          "Si un trámite ya tiene el documento, el archivo nuevo no lo pisa por su cuenta: aparece desmarcado con la marca «Ya tiene uno» y una sola línea: «Ya tiene “…”. Se conserva, salvo que lo reemplaces.». Si el tipo se asignó solo porque era el único que le quedaba al trámite (el nombre del archivo y la lectura no lo respaldan), la fila además dice «¿Tipo correcto?» y pregunta «¿Es un …? El trámite ya tiene uno (“…”). Ábrelo con «Ver» antes de reemplazarlo.»; «Reemplazar por este» aparece como un enlace discreto.",
        ],
        bullets: [
          "«Reemplazar por este»: el nuevo sustituye al actual al cargar (se avisa «Se reemplazará “…” por este archivo.»).",
          "«Conservar el actual»: el actual se queda y el nuevo no se carga.",
          "«Reemplazar en todos»: aplica el reemplazo a todos los conflictos del mismo documento. Antes pide confirmación, porque sustituye varios documentos ya cargados.",
          "Lo que cargó FLITO no se reemplaza: se lee «Lo cargó FLITO y no se reemplaza.».",
          "Las bolsas de documentos («Otro» y «Anexos generales») nunca dan conflicto: el archivo se suma a los que ya hay y no reemplaza ninguno.",
        ],
      },
      {
        id: "resultado",
        title: "7. «Carga terminada»",
        paragraphs: [
          "Al confirmar, FLIT adjunta los documentos a cada trámite y te muestra el resultado. Arriba hay tres cifras: documentos cargados, no cargados y trámites. Debajo:",
        ],
        bullets: [
          "«No se cargaron»: una tabla con cada documento que no entró y su motivo exacto (por ejemplo «Lo desmarcaste.», «Ya estaba cargado; no se reemplazó.», «El trámite ya no admite cambios.», «El archivo está protegido o dañado.» o «Falta la decisión de prenda en el trámite.»).",
          "«Lo que le sigue faltando a cada trámite»: por trámite, los documentos que aún faltan, o «Completo» si ya no le falta ninguno. Si todo entró, lo dice: «Se cargaron los N documentos.».",
          "«Nueva carga»: abre la ventana de nuevo con los mismos trámites marcados.",
          "«Volver al listado»: cierra el resultado.",
          "«Reintentar N pendientes»: solo aparece si hubo fallos técnicos (por ejemplo «No se pudo adjuntar. Inténtalo de nuevo desde el trámite.»); vuelve a intentar únicamente esos. Los demás motivos no se reintentan: se corrigen en el trámite.",
        ],
        media: [
          {
            kind: "image",
            src: "/manual/screenshots/carga-documentos-resultado.png",
            alt: "Ventana Carga terminada con las cifras de cargados, no cargados y trámites, y las tablas de lo que no se cargó y lo que sigue faltando",
            caption: "El resultado: qué se cargó, qué no y por qué, y qué sigue faltando.",
          },
          {
            kind: "diagram",
            id: "flujo-carga-documentos-varios-tramites",
            alt: "Diagrama del flujo de carga de documentos de varios trámites: marcar trámites, subir archivos o un zip, analizar, revisar lo dudoso, confirmar y ver el resultado, con reintento solo de fallos técnicos",
            caption: "De la selección al resultado: lo dudoso lo decides tú antes de que se adjunte nada.",
          },
        ],
      },
      {
        id: "casos",
        title: "8. Casos frecuentes",
        paragraphs: [],
        bullets: [
          "El botón «Cargar documentos» está deshabilitado: ninguno de los marcados es borrador o está en subsanación, o (Super Admin) marcaste varias compañías.",
          "Subiste un archivo y no aparece en la fila: revisa el mensaje de esa fila; suele ser formato no admitido, archivo vacío o de más de 20 MB.",
          "Un archivo aparece en la «Carpeta sin trámite»: la carpeta del zip no tiene un ID de trámite de los seleccionados. Asígnalo a mano o corrige el nombre de la carpeta («ID_placa») en otra carga.",
          "Marcas «Cargar» y un documento no entró: mira el motivo en «No se cargaron»; si es de prenda, complétala en el trámite y vuelve a cargarlo.",
          "Quieres cargar más de 100 trámites: hazlo en tandas de hasta 100.",
        ],
      },
    ],
  },
];

