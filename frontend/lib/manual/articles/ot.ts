import type { ManualArticle } from "../types";

export const OT_ARTICLES: ManualArticle[] = [
  {
    slug: "2-ot/13-inicio",
    title: "Inicio (Panel del Organismo)",
    audience: "Organismo de Tránsito",
    sectionId: "ot",
    keywords: [
      "inicio ot",
      "panel del organismo",
      "dashboard organismo",
      "cola de trabajo",
      "esperan mi decision",
      "pendientes en total",
      "entregados hoy",
      "tiempo mediano de decision",
      "antiguedad de lo pendiente",
      "por revisar",
      "esperando asignar placa",
      "en espera del cliente",
      "drill-down",
      "que tengo que hacer hoy",
    ],
    summary: "Qué muestra el panel al entrar como organismo: la cola de trabajo, sus indicadores y cómo priorizar el día.",
    blocks: [
      {
        id: "que-ves",
        title: "1. Qué ves al entrar",
        paragraphs: [
          "Con rol de organismo de tránsito, al iniciar sesión entras directo a «Tu cola de trabajo»: no es el panel del gestor, porque aquí no se mide producción de una empresa sino el trabajo pendiente del organismo. Si no tienes el permiso de reportes del organismo, en lugar de la cola ves «No tienes permiso para ver esta información.»: no es una falla del sistema y reintentar no la va a cargar.",
          "Arriba rota un carrusel de mensajes: el primero siempre es fijo y resume tu cola en palabras («Tienes N trámites esperando tu decisión, M llevan más de 7 días esperando» y tu mediana de decisión de hoy); detrás pueden aparecer los banners activos que publique el equipo FLIT. Los datos son del día calendario de Bogotá.",
        ],
        media: [
          {
            kind: "image",
            src: "/manual/screenshots/ot-inicio.png",
            alt: "Panel del organismo con la cola de trabajo, los cuatro indicadores, las colas por estado y la antigüedad de lo pendiente",
            caption: "El Inicio del organismo: tu cola de trabajo y su antigüedad, de un vistazo.",
          },
        ],
      },
      {
        id: "indicadores",
        title: "2. Los cuatro indicadores del panel",
        paragraphs: [
          "Junto al carrusel, cuatro tarjetas resumen tu situación de un vistazo. Con más de cero trámites detrás, la tarjeta es un enlace: clic y ves la lista exacta que la compone.",
        ],
        bullets: [
          "Esperan mi decisión: entregados que necesitan que tú apruebes o rechaces.",
          "Pendientes en total: incluye también lo que está esperando a un tercero (placa, SOAT, impuestos o al cliente).",
          "Entregados hoy: lo que te llegó en la jornada de hoy.",
          "Tiempo mediano de decisión: de los últimos 30 días. Si aún no has decidido nada en la ventana, dice «Sin decisiones aún» en vez de mostrar un número que no existe.",
        ],
      },
      {
        id: "colas",
        title: "3. En qué está esperando cada trámite",
        paragraphs: [
          "Debajo, «En qué está esperando cada trámite» reparte lo pendiente en tres colas. Solo una es tu turno; las otras dos dependen de alguien más:",
        ],
        bullets: [
          "Por revisar: espera tu decisión. Es la única de las tres donde el atraso es tuyo.",
          "Esperando asignar placa: matrícula inicial en ruta larga, radicada sin placa. Esperas a que le asignes una (o a que el gestor la pida).",
          "En espera del cliente: SOAT, impuestos o un trámite que la empresa pausó. No requiere que tú actúes; solo monitorea.",
        ],
        callouts: [
          {
            variant: "tip",
            text: "Cada cola con trámites es clic-able: abre el detalle exacto de esos trámites, con los mismos filtros con los que se calculó la tarjeta.",
          },
        ],
      },
      {
        id: "antiguedad",
        title: "4. Antigüedad de lo pendiente",
        paragraphs: [
          "«Antigüedad de lo pendiente» reparte el mismo total en cuatro tramos: 0–1 día, 2–3 días, 4–7 días y más de 7 días. El último se resalta cuando tiene algo: es la señal de que algo se está estancando.",
        ],
        bullets: [
          "Un tramo con trámites también abre su detalle al hacer clic.",
          "Un tramo en cero no es un enlace: no hay lista vacía que mostrar.",
        ],
      },
      {
        id: "actividad",
        title: "5. Actividad reciente",
        paragraphs: [
          "Debajo de la cola, dos tarjetas más miran los últimos 14 días: «Actividad» (radicados, aprobados y rechazados por día) y «En qué quedó lo recibido» (una dona con Aprobados, Rechazados —con o sin subsanación abierta—, Sin decisión —en revisión, esperando placa o esperando al cliente—, Revocados y Anulados). Es el pulso reciente, no la cola de ahora mismo.",
        ],
      },
      {
        id: "prioridad",
        title: "6. Cuándo mirarlo y cómo priorizar el día",
        paragraphs: [
          "Entra aquí antes de abrir la bandeja: en un vistazo sabes si hay algo urgente antes de perder tiempo filtrando manualmente.",
        ],
        bullets: [
          "Empieza por «Por revisar»: es la única cola que depende de ti.",
          "Dentro de «Por revisar», prioriza lo que ya aparece en «Más de 7 días» en Antigüedad: es lo que más se está envejeciendo.",
          "«Esperando asignar placa» y «En espera del cliente» no exigen acción inmediata, pero conviene revisarlas si llevan varios días sin moverse.",
        ],
        callouts: [
          {
            variant: "warning",
            title: "Si algo no carga",
            text: "Un fallo de carga se avisa con un mensaje y un botón «Reintentar»; el panel nunca muestra ceros para disimular un error, porque una cola con problemas no debe leerse como una cola sana.",
          },
        ],
      },
    ],
  },
  {
    slug: "2-ot/1-tramites-bandeja",
    title: "Bandeja de trámites (OT)",
    audience: "Organismo de Tránsito",
    sectionId: "ot",
    keywords: [
      "bandeja",
      "tramites ot",
      "client-procedures",
      "revisar tramite",
      "organismo",
      "aprobar",
      "rechazar",
      "asignar placa",
      "liberar placa",
      "corregir placa",
      "licencia de transito",
      "cargar licencias",
      "licencias en bloque",
      "adjuntar licencias",
      "motivo del rechazo",
      "pdf licencia",
      "arrastrar pdf",
      "causales",
      "consolidado",
      "por decidir",
      "atajos",
      "busqueda rapida",
      "por aprobar",
      "por preasignar",
      "transformaciones",
      "linea de tiempo",
      "modificaciones",
      "borrador",
      "sin alcance",
      "filtro de empresa",
      "tramite fuera de alcance",
      "pedir devolver estado",
      "devolucion de estado",
      "devolver estado",
      "solicitud de devolucion",
      "RUNT confirmado",
      "documento historico",
    ],
    summary: "Revisar, filtrar y decidir trámites radicados por compañías cliente; asignar, corregir y liberar placas; cargar licencias de tránsito en bloque.",
    blocks: [
      {
        id: "acceso",
        title: "1. Cómo entrar y qué muestra",
        paragraphs: [
          "Con rol de administrador del organismo, «Trámites» en el dock abre la bandeja del hub. Solo ves trámites que las compañías ya te entregaron: Borrador, Preparado y Anulado no llegan aquí.",
          "La cabecera cuenta el universo completo por clase de trabajo: Preasignación (radicados sin placa), Asignado (con placa; el gestor gestiona SOAT e impuestos), Entregado (esperando tu decisión), Aprobado, Solicitud de revocatoria, Rechazado (desde entregado o desde preasignación) y Revocado. Las pestañas Todos, Matrículas, Traspaso y Otros trámites acotan la tabla y las tarjetas a esa familia; en Traspaso y Otros no hay Preasignación ni Asignado. Pulsar una tarjeta filtra la tabla. La bandeja abre en Entregado: es tu trabajo pendiente.",
        ],
        bullets: [
          "Búsqueda libre «Radicado, placa o VIN · varios con coma»: el radicado casa exacto; placa, VIN, nombre y documento de las partes y razón social de la compañía, por texto parcial. Para buscar varios radicados, placas o VIN a la vez, sepáralos con coma (por ejemplo «AAA111, BBB222»): la bandeja trae los que coincidan con cualquiera.",
          "«Búsqueda rápida»: los atajos «Por aprobar» (entregados a la espera de tu decisión), «Por preasignar» (radicados sin placa) y «Revocatorias» (aprobados con una solicitud de revocatoria activa) resaltan y filtran de una vez la tarjeta correspondiente, sin tener que ubicarla en la cabecera.",
          "La barra de la bandeja es la misma barra clara del listado, sin «Prioritarios» ni «Acciones»: las pestañas Todos, Matrículas, Traspaso y Otros trámites traen su total (por ejemplo «Matrículas (256)») y ese total respeta la búsqueda y los filtros puestos; a la izquierda están el buscador y los botones «Periodo», «Filtros» (con el número de filtros aplicados) y «Columnas»; a la derecha, «Actualizar» (solo el icono) y «Exportar». Los filtros aplicados se ven como chips, con «Limpiar todo». «Periodo» filtra por fecha de radicación y «Filtros» usa la gramática de Consultas (campo, operador, valores; en Placa, VIN e ID/Radicado puedes poner varios valores separados por coma, uno por línea o pegar una columna de Excel; lo mismo en el filtro de cada columna).",
          "«Exportar» genera un Excel con todas las filas que cumplen los filtros, no solo la página.",
          "Pulsa «Columnas» para elegir qué ver. Arrastra cada columna por su asa (⋮⋮) para cambiar el orden; con el teclado, ponte en el asa y usa las flechas ↑ y ↓. Para cambiar el ancho, arrastra el borde derecho de la cabecera; doble clic en ese borde la deja como estaba, y con el teclado usa ← y →. «Por defecto», arriba en el panel, vuelve a las columnas, al orden y a los anchos de siempre. Todo se guarda solo, por usuario y por tabla: al volver sigues viendo la tabla como la dejaste.",
          "En las pestañas «Todos» y «Matrículas» puedes activar la columna «Dígito de placa» desde «Columnas». Muestra el dígito que pidió el cliente al radicar sin placa: «Termina en 3» en carros, «Inicia en 7» en motos y motocarros, «Sin preferencia» si no pidió ninguno y «—» si el vehículo ya traía placa. En «Todos», las filas que no son matrícula quedan con la celda vacía. No viene activada por defecto y no aparece en las pestañas Traspaso ni Otros trámites.",
          "En todas las pestañas puedes activar la columna «Motivo del rechazo» desde «Columnas». En los trámites rechazados muestra el motivo que escribiste al rechazar en máximo 2 líneas; si es largo, «Ver completo» abre una ventanita con el texto íntegro; en los que no están rechazados verás «—», y si un rechazo antiguo no guardó motivo, «Sin motivo registrado». No viene activada por defecto y, si está visible, también sale en el Excel. Aunque la ocultes, el motivo se sigue leyendo en el detalle del trámite rechazado, con quién rechazó y cuándo.",
          "Solo ves los trámites de los clientes de tu alcance (ver «Clientes que gestiona una persona»). El filtro «Empresa» ofrece únicamente esos clientes; si no tienes ninguno ves «Sin empresas en tu alcance». Si guardaste o abriste un enlace con un cliente que ya no está en tu alcance, el filtro se quita solo y ves «Se quitó el filtro de empresa: ese cliente ya no está en tu alcance.». Si no hay trámites para mostrar, dice «No hay trámites en tu alcance.».",
          "Si abres el detalle de un trámite de un cliente fuera de tu alcance (por ejemplo desde un enlace antiguo) ves «Sin alcance»: «No tienes alcance sobre este trámite: el cliente no está en tu asignación.», con el botón «Volver a la bandeja». Si intentas una acción sobre un trámite así, ves ese mismo aviso y no se ejecuta. Pídele a un Administrador OT que te asigne el cliente.",
        ],
        media: [
          {
            kind: "image",
            src: "/manual/screenshots/ot-bandeja-sin-empresas.png",
            alt: "Bandeja de trámites de una persona sin clientes en su alcance: el filtro Empresa cliente dice «Sin empresas en tu alcance» y la tabla dice «No hay trámites en tu alcance.»",
            caption: "Sin clientes en tu alcance: el filtro Empresa no ofrece opciones y la bandeja lo dice.",
          },
          {
            kind: "image",
            src: "/manual/screenshots/ot-tramite-sin-alcance.png",
            alt: "Pantalla «Sin alcance» sobre la bandeja, con el mensaje y el botón «Volver a la bandeja»",
            caption: "Al abrir un trámite de un cliente que no está en tu alcance.",
          },
        ],
      },
      {
        id: "placa",
        title: "2. Cola de placa (matrícula inicial en ruta larga)",
        paragraphs: [],
        bullets: [
          "Preasignación → «Asignar placa»: escribe la placa libre que le vas a dar al trámite. El dígito de preferencia que indicó el gestor aparece como guía, sin obligarte a nada: «Inicia en N» en motos y clases equivalentes, «Termina en N» en las demás. El trámite puede llegar aquí sin la firma del actor: se exige cuando el gestor lo envía con la placa ya asignada. Al asignar, el trámite pasa a Asignado y la compañía recibe correo.",
          "Asignado → «Corregir placa»: una única corrección dentro de la hora siguiente a la asignación. Vencida la hora, la acción se deshabilita.",
          "Asignado → «Liberar placa» (con motivo): el trámite vuelve a Preasignación y la placa queda disponible. Queda en el historial.",
          "El gestor, en Asignado, gestiona SOAT e impuestos y «Envía al OT»: el trámite entra a Entregado.",
        ],
      },
      {
        id: "decision",
        title: "3. Revisión y decisión",
        paragraphs: [
          "Abre un trámite para ver el expediente, organizado en acordeones independientes que puedes tener abiertos a la vez: vehículo, propietario y actores; transformaciones declaradas (si el vehículo cambió color, combustible o carrocería frente a lo que dice RUNT, aquí ves el antes y el después); documentos del gestor («Ver documentos»), consolidado («Ver consolidado») y el historial. El panel «Pendientes antes de decidir» lista lo que falta (por ejemplo SOAT vigente cuando la regla aplica).",
          "«Línea de Tiempo del Trámite», o el chip de estado, muestra cada cambio en tarjetas, también lo ocurrido cuando el trámite todavía estaba en borrador. El título de la tarjeta es el dato. Una bandera de transformación (color, carrocería, combustible o blindaje) se lee Sí o No. Dentro van gestor, correo, empresa, rol, fecha y hora de Colombia, y el detalle con el valor anterior y el nuevo. La de más abajo es la vigente. Si no hay cambios dice «Todavía no hay modificaciones»; si está cargando o falla, lo dice. Solo lo ves en un trámite que ya puedes abrir: un borrador que no te corresponde no llega a esta bandeja.",
          "El consolidado se mantiene al día solo: si el gestor o el organismo cambian un dato, un documento o la placa, el FUR y el consolidado se vuelven a generar en segundos. No hace falta pedir que lo limpien para ver el cambio.",
          "Si el equipo FLIT actualizó un documento, en la línea de tiempo verás «Cambio de documento» con el nombre del documento, «Ejecutado por», el motivo y un bloque con el archivo nuevo, con «Ver». En los documentos del trámite aparece solo el vigente; el reemplazado lo conserva el equipo FLIT. El consolidado anterior se retira del trámite; si ya se había radicado, el maestro no se vuelve a armar.",
          "Los documentos que genera FLIT (FUR, mandato, solicitud, certificados y consolidados) se ven y se descargan con el nombre «tipo_radicado_placa.pdf», por ejemplo «consolidado_maestro_FT1-0000101_AAA111.pdf». Si el trámite no tiene placa, el nombre termina en «SIN-PLACA». Los documentos que subió el gestor o el equipo conservan el nombre original del archivo.",
          "Los documentos y el consolidado se abren en una pestaña nueva del navegador, a pantalla completa, con el nombre del archivo arriba; si lo descargas desde el visor del navegador queda con ese mismo nombre (la pestaña sirve por 5 minutos; después, ábrelo de nuevo desde el trámite); el documento que abres queda marcado como revisado igual que antes. Si no se puede abrir o ver, el aviso sale en la pantalla con «Descargar».",
        ],
        bullets: [
          "Aprobar: opcionalmente arrastra el PDF de la Licencia de Tránsito a la zona «Arrastra el PDF de la licencia de tránsito» (o pulsa «elige un archivo»). Solo acepta PDF: si sueltas otro tipo de archivo verás «Este archivo no es un PDF.» y, si ya tenías un PDF listo, se conserva. Con el PDF listo aparece «PDF listo para adjuntar al aprobar» y puedes quitarlo antes de aprobar. El sistema la analiza con OCR y te dice si parece una LT y si la placa/VIN leídos coinciden con el trámite; el análisis nunca bloquea. Si hay varios mandatarios válidos, eliges uno de los que te muestra el sistema. La LT también se puede adjuntar después desde la fila aprobada («Adjuntar LT»).",
          "Rechazar: marca las causales del catálogo que apliquen (dependen de la familia: matrícula o traspaso) y describe qué debe corregirse. El gestor podrá subsanar y reenviar sin volver a borrador.",
          "Decidir revocatoria: solo en aprobados con solicitud activa (ver «Decidir solicitudes de revocatoria»).",
          "Pedir devolver estado: disponible en Aprobado y Asignado, y solo si no hay una solicitud previa (pendiente, aprobada o rechazada). Si el trámite ya está confirmado en el RUNT, el sistema lo avisa al enviar y la solicitud no se registra. Si el RUNT no responde, verás «No pudimos consultar el RUNT. Inténtalo de nuevo.» y puedes volver a enviarlo. Las observaciones son obligatorias. Al enviar, se notifica al buzón de soporte; la asignación no cambia hasta que el super admin decida. Si la solicitud fue rechazada, el botón no vuelve a aparecer en ese trámite.",
        ],
        callouts: [
          {
            variant: "warning",
            title: "Trazabilidad",
            text: "Toda decisión queda en el historial del trámite con fecha y hora, y dispara el correo correspondiente a la compañía. Si tu organismo opera en Quipux, la consola está en solo lectura: decides allí, no aquí.",
          },
          {
            variant: "info",
            title: "Devolución de estado aprobada",
            text: "Si el super admin aprueba una devolución de Aprobado, el trámite vuelve a Entregado y el Formulario Único de esa aprobación queda como documento histórico — no es el vigente, pero el archivo se conserva. Si la devolución es de Asignado, el trámite vuelve a Preasignación y la placa queda disponible. Al aprobar se consulta de nuevo el RUNT: si el trámite ya está confirmado, no se puede aprobar la devolución y solo queda rechazarla; si la consulta falla, puedes reintentar.",
          },
        ],
        media: [
          {
            kind: "diagram",
            id: "flujo-decision-ot",
            alt: "Diagrama del flujo de decisión del organismo: revisar el expediente, asignar placa si aplica, y aprobar o rechazar con causal, con retorno a subsanación si se rechaza",
            caption: "La decisión de punta a punta: revisar, placa si aplica, aprobar o rechazar con causal.",
          },
        ],
      },
      {
        id: "cargar-licencias",
        title: "4. Cargar licencias de tránsito en bloque",
        paragraphs: [
          "Para adjuntar la Licencia de Tránsito (LT) a muchos trámites ya Entregados o Aprobados sin abrirlos uno por uno. Solo adjunta: el trámite sigue en su estado y no se aprueba ni se cambia nada.",
        ],
        bullets: [
          "1. Marca los trámites con las casillas (o «Seleccionar todos (del filtro)»). Junto a «Descargar ZIP» aparece «Cargar licencias». Si ninguno marcado está Entregado o Aprobado, el botón queda apagado y dice «Solo se cargan licencias en trámites Entregados o Aprobados.»; si tu organismo radica con Quipux, dice «Tu organismo radica con Quipux: aquí no se cargan licencias.». Entran hasta 100 trámites por carga.",
          "2. En «Cargar licencias · N trámites» suelta los PDF (máx. 20 MB cada uno) en la zona general o pulsa «elige archivos». No hay que decir a qué trámite va cada uno: se asigna por el ID, la placa o el VIN del nombre del archivo, o por lo que se lee en el documento. Pulsa «Analizar licencias».",
          "3. Sigue trabajando: la tarjeta «Carga de licencias» dice «Analizando licencias…» y, al terminar, «Lista para revisar» con «Revisar» y «Descartar». Solo puedes tener una carga en curso a la vez; si intentas otra, «Retomar» abre la que ya existe.",
          "4. En «Revisa antes de cargar» cada licencia muestra su trámite, cómo se asignó («Por el ID en el nombre», «Por la placa leída en el documento»…) y el cotejo de placa y VIN: si no coinciden, lo ves en rojo con lo que dice el trámite y lo que dice la licencia. Lo dudoso llega desmarcado con su razón: «Sin asignar» (elige el trámite en «Asignar a trámite…» y márcala), «Otro vehículo», «No parece licencia», «Revisar» (placa o VIN con un carácter distinto) o «Repetida» (dos archivos para el mismo trámite: marca el que sirve y el otro se desmarca solo). Si el trámite ya tiene una licencia aparece «Ya tiene una» y «Reemplazar por este». Abre cualquier archivo con «Ver». Si el OCR no responde, la licencia se carga sin validar y no se bloquea nada.",
          "5. Pulsa «Cargar N licencias». El resultado dice «N licencias adjuntadas. Los trámites siguen en su estado.» y lista cada trámite como Adjuntada, Reemplazada o «No se cargó» con el motivo. «Cerrar» recarga la bandeja; «Nueva carga» vuelve a abrir la ventana con los mismos trámites.",
        ],
        callouts: [
          {
            variant: "warning",
            title: "Antes de confirmar",
            text: "Nada se adjunta hasta que pulses «Cargar N licencias». Lo desmarcado no se carga, y reemplazar una licencia que el trámite ya tiene solo ocurre si tú lo decides en esa fila.",
          },
        ],
      },
    ],
  },
  {
    slug: "2-ot/3-reportes",
    title: "Reportes del Organismo",
    audience: "Organismo de Tránsito",
    sectionId: "ot",
    keywords: [
      "reportes ot",
      "indicadores",
      "estadisticas organismo",
      "exportar",
      "kpi ot",
      "ahora mismo",
      "analisis",
      "informe",
      "revisores",
      "consultas personalizadas",
      "firmado por todas las partes",
      "falta firmar",
      "programacion y alertas",
    ],
    summary: "Cinco pestañas para mirar tu operación como organismo: la cola de ahora, por qué rechazas, qué recibiste, qué hizo cada revisor y tu propia consulta.",
    blocks: [
      {
        id: "acceso",
        title: "1. Acceso",
        paragraphs: [
          "Dock → Reportes abre la consola del hub, en /admin/transit-offices/{id}/reportes. Es distinta del módulo Reportes que ve un gestor: aquí el organismo mira hacia las empresas que le radican, no al revés.",
        ],
      },
      {
        id: "pestanas",
        title: "2. Las cinco pestañas",
        paragraphs: [
          "Cada pestaña trae solo los filtros que necesita: la de «Ahora mismo» no tiene selector de fechas porque describe este momento, no un rango.",
        ],
        bullets: [
          "Ahora mismo: qué tienes en la cola en este momento, sin fechas.",
          "Análisis: por qué rechazas y qué calidad de radicación te llega, con rango de fechas.",
          "Informe: qué recibiste en un periodo y en qué acabó, trámite a trámite.",
          "Revisores: qué hizo cada persona del organismo en un periodo (aprobaciones, rechazos, tiempos).",
          "Consultas personalizadas: arma tu propia búsqueda con la gramática de campo/operador/valor, guárdala y expórtala.",
        ],
      },
      {
        id: "programacion",
        title: "3. Programación y alertas",
        paragraphs: [
          "El botón «Programación y alertas», junto a las pestañas, abre un panel con tres partes: Programaciones (envíos periódicos por correo), Alertas (avisos cuando una cifra cruza un umbral) e Historial de alertas. Puedes programar directamente una consulta guardada desde «Consultas personalizadas».",
        ],
      },
      {
        id: "uso",
        title: "4. Buenas prácticas",
        paragraphs: [
          "Usa los mismos filtros de fecha que usarías en auditorías internas. Si un número no cuadra, cruza con la bandeja: los reportes se calculan con los mismos estados que ves ahí.",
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
    slug: "2-ot/4-usuarios",
    title: "Usuarios del Organismo",
    audience: "Organismo de Tránsito",
    sectionId: "ot",
    keywords: [
      "usuarios ot",
      "invitar",
      "rol ot_admin",
      "gestor ot",
      "gestionar usuarios organismo",
      "suspender",
      "acceso denegado",
      "cancelar invitacion",
      "usuario ya creado",
      "correo duplicado",
      "permisos por modulo",
      "permisos individuales",
      "fuera de tu tope",
      "auditoria de permisos",
      "filtrar usuarios",
      "buscar usuario",
      "clientes que gestiona",
      "clientes especificos",
      "todos los clientes",
      "restringir clientes",
      "alcance de clientes",
      "todos excepto reservados",
      "cliente reservado",
      "reservado por",
    ],
    summary: "Invitar y administrar cuentas del perfil OT (Administrador OT y Gestor OT), ajustar sus permisos y elegir qué clientes gestiona cada uno.",
    blocks: [
      {
        id: "alcance",
        title: "1. Alcance",
        paragraphs: [
          "Usuarios, en el dock del hub, es del Administrador OT: invita, edita y cancela invitaciones de las cuentas de tu Organismo de Tránsito. Un Gestor OT solo la ve si el administrador le habilita el módulo Usuarios, y aun así no invita administradores ni cambia roles.",
          "No administra usuarios de compañías cliente; eso corresponde al AdminCompany de cada tenant.",
        ],
      },
      {
        id: "invitar",
        title: "2. Invitar un usuario",
        paragraphs: [],
        bullets: [
          "Dock → Usuarios (hub OT).",
          "Completa nombre, correo y rol. El rol es obligatorio, también para el administrador: hasta que lo eliges, «Enviar invitación» queda deshabilitado y ves «Elige el rol de la persona.». El invitado recibe un enlace para activar su cuenta.",
          "Elige «Gestor OT» para quien solo opera la bandeja de trámites; «Administrador OT» para quien administra el organismo. Puedes cambiar entre los dos desde «Acciones» → «Editar usuario» en su fila.",
          "Verifica que el correo sea institucional del OT cuando la política lo exija.",
          "Cada correo corresponde a un solo usuario en toda la plataforma, sin importar la compañía ni las mayúsculas (Juan@empresa.com y juan@empresa.com son el mismo). El correo se guarda siempre en minúsculas. Si ya existe un usuario con ese correo, o ya hay una invitación pendiente para él en cualquier compañía, la invitación no se crea, ves «El usuario ya se encuentra previamente creado» y el campo de correo queda marcado en rojo; corrige el correo para continuar.",
          "Una invitación pendiente se reenvía con el ícono «Reenviar invitación» de su fila y se cancela desde «Acciones» → «Cancelar invitación». Si el rol quedó mal, «Acciones» → «Corregir rol» lo cambia sin reenviar el correo; la invitación sigue pendiente.",
          "Al cambiar el rol de una persona desde «Editar usuario», si tiene permisos individuales de ese producto el sistema te avisa cuántos se eliminarán («Este usuario tiene 3 permisos individuales de este producto que se eliminarán al cambiar su rol. Los de otros productos se conservan.»). El rol solo cambia si confirmas con «Cambiar rol»; «Mantener rol actual» no cambia nada. El aviso de un permiso individual dice que entra en vigor en el siguiente refresco de la sesión, como máximo 15 minutos.",
        ],
      },
      {
        id: "permisos-modulo",
        title: "3. Permisos por módulo de una persona",
        paragraphs: [
          "Además del rol, puedes ajustar los permisos de una persona de tu organismo sin cambiarle el rol. En su fila abre «Acciones» y elige «Permisos por módulo»: cada módulo y cada acción muestra su origen: «Heredado del rol», «Individual» (un permiso que se le dio o quitó solo a esa persona) o «Parcial».",
        ],
        bullets: [
          "1. Dock → Usuarios; en la fila de la persona abre «Acciones» y elige «Permisos por módulo».",
          "2. Activa o desactiva una acción con su interruptor, o usa «Habilitar módulo» y «Denegar módulo» para todo el módulo.",
          "3. «Volver al rol» deja el permiso como lo dicta el rol. Cada permiso individual dice quién lo otorgó y cuándo.",
          "Un Gestor OT entra con la bandeja de trámites y el Inicio. Para que use otro módulo (por ejemplo Documentos, Mandatos o Webhooks), habilítaselo aquí; aparece en su dock al volver a ingresar. Webhooks está en Administración cuando la persona tiene ese permiso.",
          "Aquí ves los módulos del organismo y, si puedes otorgarlo, «Reenviar validación de identidad».",
        ],
        callouts: [
          {
            variant: "info",
            text: "Los permisos de otro administrador, y los tuyos, solo se pueden ver: la pantalla aparece en solo lectura con el aviso «Solo el Super Admin puede modificar los permisos de un administrador.». Si la persona no tiene rol de administrador, los controles están habilitados.",
          },
          {
            variant: "warning",
            text: "Solo puedes dar permisos que tú mismo tienes (tu tope). Lo que queda fuera de tu tope aparece deshabilitado, y «Habilitar módulo» solo aplica las acciones dentro de tu tope. Si la persona ya tiene un permiso fuera de tu tope que dio otro administrador, verás «Fuera de tu tope»: puedes quitarlo, pero no volver a otorgarlo.",
          },
        ],
      },
      {
        id: "clientes-que-gestiona",
        title: "4. Clientes que gestiona una persona",
        paragraphs: [
          "Por defecto, cada persona de tu organismo ve y gestiona los trámites de todas las compañías cliente. Puedes limitarla: desde ese momento solo ve las compañías de su alcance en la bandeja de trámites, el Inicio, los reportes, las consultas, los lotes, las revocatorias y los mandatarios. Aplica a cualquier rol, también a otro Administrador OT.",
          "Un cliente queda «reservado» cuando a alguna persona de tu organismo se le asignó con «Clientes específicos». Reservar sirve para que ese cliente lo atienda un equipo concreto sin que lo vea el resto.",
          "Esta opción es del Administrador OT y del Super Admin. Un Gestor OT, aunque tenga habilitado el módulo Usuarios, no la ve.",
        ],
        bullets: [
          "1. Dock → Usuarios; en la fila de la persona abre «Acciones» → «Editar usuario».",
          "2. En «Clientes que gestiona» elige una de las tres opciones. «Todos los clientes»: verá todos los clientes del organismo, también los reservados y los que se agreguen después. «Todos excepto reservados»: verá los clientes que nadie tiene reservados, incluidos los que se agreguen después; si otra persona reserva un cliente, esta deja de verlo, y si se libera, vuelve a verlo. «Clientes específicos»: verá solo los que marques.",
          "3. Con «Clientes específicos», busca por nombre o NIT y marca una o más compañías. Si un cliente ya está reservado ves «Reservado por …» con el nombre de quien lo tiene; es solo informativo, puedes marcarlo igual y compartirlo. Si no marcas ninguno ves «Elige al menos un cliente o vuelve a «Todos los clientes».» y no puedes guardar.",
          "4. Con «Todos excepto reservados» no hay nada más que elegir: el botón Guardar queda habilitado.",
          "5. Guarda. Ves «Asignación de clientes guardada.» El cambio aplica de inmediato: si le quitas un cliente, deja de ver sus trámites aunque los estuviera gestionando, y los consolidados pendientes de ese cliente en sus lotes ya no se entregan.",
          "Al invitar a alguien también eliges sus clientes en «Clientes que gestiona»; por defecto queda en «Todos los clientes».",
          "En la tabla, debajo del rol de cada persona, ves «Todos los clientes», «Todos excepto reservados» o cuántos clientes tiene asignados («1 cliente», «3 clientes»).",
          "Una compañía nueva que empiece a trabajar con tu organismo la ven quienes están en «Todos los clientes» o «Todos excepto reservados»; a quienes tienen clientes específicos debes asignársela.",
          "Invitar a una persona no reserva clientes: una invitación pendiente no aparece en «Reservado por».",
        ],
        media: [
          {
            kind: "image",
            src: "/manual/screenshots/ot-usuarios-alcance.png",
            alt: "Editar usuario con la sección «Clientes que gestiona»: las opciones Todos los clientes, Todos excepto reservados y Clientes específicos, y un cliente marcado «Reservado por Administrador OT Sabaneta»",
            caption: "«Clientes que gestiona» en Editar usuario: las tres opciones y quién reservó cada cliente.",
          },
        ],
        callouts: [
          {
            variant: "info",
            text: "No puedes cambiar tus propios clientes: al editarte ves «No puedes cambiar tu propio alcance de clientes. Pídeselo a otro administrador.». Pídeselo a otro Administrador OT o al Super Admin.",
          },
          {
            variant: "warning",
            text: "Si a ti te asignaron clientes específicos, solo puedes repartir esos mismos clientes: «Todos los clientes» aparece deshabilitado con el aviso «Solo puedes asignar los clientes que tú gestionas.». Las opciones «Todos los clientes» y «Todos excepto reservados» aparecen deshabilitadas, y en «Reservado por» solo ves a las personas de tu alcance; si lo reservó alguien fuera de él, dice «Reservado por otro usuario». Las personas que invites quedan con tus mismos clientes, y al registrar o editar un mandatario solo puedes asociarle tus compañías (las asociaciones que ya tenía con otras compañías se conservan).",
          },
        ],
      },
      {
        id: "auditoria-permisos",
        title: "5. Auditoría de permisos",
        paragraphs: [
          "Usuarios tiene dos pestañas: «Usuarios» (la tabla de personas, con buscador, selectores de perfil, rol y estado, un embudo en cada columna para filtrarla, y el botón «Invitar usuario»; ver «Tablas: cómo leerlas y moverte entre páginas») y «Auditoría de permisos», con el registro de cada cambio de permisos individuales hecho en tu organismo: fecha y hora (DD/MM/AAAA HH:mm), el administrador que lo hizo, la persona afectada, el permiso, la acción (otorgó, denegó, volvió al rol) y el valor antes y después. La pestaña «Usuarios» te devuelve a la tabla.",
          "Solo ves los registros de las personas de tu organismo. Puedes filtrar por usuario y por administrador; no hay filtro de compañía porque siempre es el tuyo. Si el servicio no responde, verás un aviso de error con el botón «Reintentar».",
        ],
      },
      {
        id: "seguridad",
        title: "6. Seguridad",
        paragraphs: [
          "Suspender temporalmente, desactivar indefinidamente, eliminar o restaurar una cuenta ya no lo hace el organismo: son acciones exclusivas del equipo FLIT (Super Admin). Tú, como administrador del organismo, invitas, editas datos y cancelas invitaciones pendientes; para lo demás, escala el caso a FLIT.",
        ],
      },
    ],
  },
  {
    slug: "2-ot/5-reglas",
    title: "Reglas del Organismo",
    audience: "Super Admin",
    sectionId: "ot",
    keywords: ["reglas", "rules", "politicas ot", "configuracion ot", "conformacion", "super admin", "exclusivo flit"],
    summary: "Reglas operativas que gobiernan cómo un organismo procesa trámites. Hoy es una pantalla exclusiva del equipo FLIT.",
    blocks: [
      {
        id: "que-son",
        title: "1. Qué son las Reglas",
        paragraphs: [
          "Esta configuración la administra el equipo FLIT (Super Admin); el organismo de tránsito no la edita, solo ve su efecto en su bandeja del hub. Si un usuario del organismo entra por URL directa a esta pantalla, recibe acceso denegado.",
          "Reglas parametriza criterios de conformación, validaciones automáticas y comportamiento del hub frente a cada tipo de trámite, para el organismo cuyo hub estás administrando.",
          "Impacta qué ve el revisor del organismo al abrir un expediente y qué acciones tiene permitidas: un ajuste aquí se nota allá, sin que el organismo toque nada.",
        ],
      },
      {
        id: "editar",
        title: "2. Cuándo editarlas",
        paragraphs: [],
        bullets: [
          "Cambio normativo o de procedimiento interno del organismo.",
          "Nuevo convenio con compañías que exige criterio distinto.",
          "Corrección de falsos positivos en validaciones automáticas.",
        ],
        callouts: [
          {
            variant: "warning",
            text: "Cambios en Reglas pueden afectar trámites en curso del organismo. Coordina con el organismo antes de desplegar ajustes amplios.",
          },
        ],
      },
    ],
  },
  {
    slug: "2-ot/6-documentos",
    title: "Documentos del Organismo",
    audience: "Organismo de Tránsito",
    sectionId: "ot",
    keywords: [
      "documentos ot",
      "parametrizacion documental",
      "tags documentos",
      "orden documentos",
      "precedencia",
      "prelacion",
      "etiquetas",
      "acceso denegado",
    ],
    summary: "Ordena los documentos del expediente. Exclusivo del administrador del organismo; un operador ve acceso denegado.",
    blocks: [
      {
        id: "uso",
        title: "1. Para qué sirve y quién entra",
        paragraphs: [
          "Documentos, en el dock del hub, es exclusivo del administrador del organismo (rol ot_admin): un operador que intente abrirlo recibe acceso denegado.",
          "Define el orden en que ves los soportes dentro del expediente de cada trámite: prelación, es decir, en qué página del consolidado va cada tipo de documento.",
        ],
      },
      {
        id: "prelacion",
        title: "2. Pestaña Prelación",
        paragraphs: [
          "Elige el tipo de trámite y arrastra un documento —o usa las flechas y Enter— hasta la página que quieres que ocupe. El orden nuevo aplica a partir de la próxima generación del expediente; no reordena expedientes ya generados.",
        ],
        callouts: [
          {
            variant: "info",
            text: "Etiquetas y el interruptor del documento de prenda por override ya no aparecen para el administrador del organismo: quedaron exclusivos del equipo FLIT (Super Admin). Tú, como organismo, solo ves y ajustas la Prelación.",
          },
        ],
      },
    ],
  },
  {
    slug: "2-ot/7-requisitos",
    title: "Requisitos documentales (OT)",
    audience: "Super Admin",
    sectionId: "ot",
    keywords: [
      "requisitos",
      "requirements",
      "documentos requeridos ot",
      "overrides",
      "obligatorio",
      "opcional",
      "super admin",
      "exclusivo flit",
    ],
    summary: "Exigir, relajar u ordenar documentos por tipo de trámite para un organismo. Hoy es una pantalla exclusiva del equipo FLIT.",
    blocks: [
      {
        id: "concepto",
        title: "1. Catálogo vs override",
        paragraphs: [
          "Esta configuración la administra el equipo FLIT (Super Admin); el organismo de tránsito no la edita, solo ve su efecto en su bandeja del hub. Un usuario del organismo que entre por URL directa recibe acceso denegado.",
          "FLIT tiene requisitos base por tipo de trámite (catálogo global). Desde aquí aplicas overrides para el organismo cuyo hub administras: marcas un documento obligatorio u opcional solo para ese organismo.",
        ],
      },
      {
        id: "flujo",
        title: "2. Flujo de trabajo",
        paragraphs: [],
        bullets: [
          "Abre Requisitos en el hub OT.",
          "Selecciona tipo de trámite y documento del catálogo.",
          "Define obligatoriedad, orden o excepciones según la UI disponible.",
          "Valida con un trámite de prueba en DEV/QA antes de producción.",
        ],
      },
      {
        id: "impacto",
        title: "3. Impacto en el Gestor",
        paragraphs: [
          "Los gestores de las compañías cliente verán los requisitos resultantes en el wizard al crear instancias contra ese organismo. Cambios retroactivos no suelen alterar instancias ya radicadas.",
        ],
      },
    ],
  },
  {
    slug: "2-ot/8-ayuda-dr-flit",
    title: "Ayuda con DR. FLIT (OT)",
    audience: "Organismo de Tránsito",
    sectionId: "ot",
    keywords: [
      "dr flit ot",
      "necesito ayuda",
      "manual ot",
      "buscar placa ot",
      "buscar radicado",
      "asistente",
      "inteligencia artificial",
      "caso de soporte",
      "autorizacion de datos",
    ],
    summary:
      "Escríbele con tus palabras: responde dudas del hub citando el manual, localiza trámites de tu bandeja y radica casos de soporte.",
    blocks: [
      {
        id: "escribir",
        title: "1. Escríbele con tus palabras",
        paragraphs: [
          "Abre el asistente con el botón flotante y escribe directo: «¿cómo asigno una placa?», «¿cómo decido una revocatoria?». DR. FLIT responde con base en el manual del Organismo y cita al final los artículos de donde salió la respuesta, con enlace para abrirlos. Si tu pregunta no es clara, te pregunta de vuelta; si no tiene la respuesta, te lo dice y te ofrece escalar a soporte.",
          "La primera vez te pedirá autorizar el tratamiento de datos (Ley 1581 de 2012): «Acepto y continuar» para usar la inteligencia artificial, o «Ahora no» para seguir con el menú clásico sin ella. Solo se pide una vez por versión del aviso.",
        ],
        bullets: [
          "Solo verás artículos del Organismo y los transversales; la documentación del Gestor no aplica a tu perfil.",
          "El chat con inteligencia artificial tiene un tope diario de mensajes; al alcanzarlo el menú sigue funcionando y al día siguiente se reactiva solo.",
          "Si el asistente no está disponible, responde el buscador del manual con una «respuesta rápida» y los enlaces.",
        ],
      },
      {
        id: "busqueda",
        title: "2. Búsquedas operativas",
        paragraphs: [
          "Pídelo en el chat («busca la placa ABC123», «muéstrame el radicado 12») o usa los chips de Gestión: Placa, VIN, Trámite o Cliente (nombre, documento o razón social). Los resultados salen de tu bandeja: solo trámites que las compañías ya te entregaron, con la compañía radicadora en cada tarjeta y una pista de qué sigue según el estado.",
        ],
      },
      {
        id: "normativa-soporte",
        title: "3. Normativa y soporte",
        paragraphs: [],
        bullets: [
          "Ayuda → Normativa abre la Resolución 20233040017145 de 2023: los requisitos que puede exigir tu organismo son los del Título 5 y no otros (art. 5.1.1).",
          "Para reportar un problema, cuéntaselo al chat o entra por Ayuda → Soporte: el formulario llega con tu correo, organismo y fecha precargados; completa el detalle, la frecuencia y la prioridad, adjunta evidencias si quieres, revisa el resumen y pulsa «Confirmar y radicar caso». Recibes tu número de caso al instante.",
          "Si el sistema de soporte no responde en ese momento, verás los canales de contacto y podrás reintentar sin perder lo escrito.",
        ],
      },
    ],
  },
  {
    slug: "2-ot/9-revocatorias",
    title: "Decidir solicitudes de revocatoria",
    audience: "Organismo de Tránsito",
    sectionId: "ot",
    keywords: [
      "revocatoria",
      "revocatorias",
      "decidir revocatoria",
      "aprobar revocatoria",
      "rechazar revocatoria",
      "revocado",
      "solicitud de revocatoria",
    ],
    summary: "Cómo ver, revisar y decidir las solicitudes de revocatoria que envían las compañías sobre trámites aprobados.",
    blocks: [
      {
        id: "que-es",
        title: "1. Qué es",
        paragraphs: [
          "Una compañía puede pedir que revoques un trámite que ya aprobaste, dentro de la ventana que tú configuras. El trámite sigue Aprobado mientras decides; solo cambia si apruebas la solicitud. El organismo ya no revoca por su cuenta: la única vía es aprobar una solicitud del gestor.",
        ],
      },
      {
        id: "donde",
        title: "2. Dónde verlas",
        paragraphs: [],
        bullets: [
          "Tarjeta «Solicitud de revocatoria» en la cabecera de la bandeja: cuenta los aprobados con una solicitud esperando decisión y filtra la tabla al pulsarla. El atajo «Revocatorias» de la búsqueda rápida hace lo mismo, sin buscar la tarjeta en la cabecera.",
          "Distintivo «Revocatoria solicitada» / «Revocatoria en revisión» en la fila.",
          "Vista «Revocatorias» del hub: listado de todas las solicitudes (activas y cerradas) con filtros por fecha y estado.",
        ],
      },
      {
        id: "decidir",
        title: "3. Decidir",
        paragraphs: [
          "En la fila, «Decidir revocatoria» abre el cuadro con el motivo del gestor y su documento de soporte (PDF). Elige:",
        ],
        bullets: [
          "Aprobar revocatoria (motivo opcional): el trámite pasa a Revocado, se liberan placa y VIN y la documentación queda histórica.",
          "Rechazar revocatoria (motivo obligatorio): el trámite permanece Aprobado y la solicitud queda cerrada como rechazada.",
        ],
        media: [
          {
            kind: "diagram",
            id: "flujo-revocatoria",
            alt: "Diagrama del flujo de una revocatoria: la compañía la solicita con motivo, el organismo decide, y el trámite queda Revocado con placa liberada o sigue Aprobado si se rechaza",
            caption: "El mismo flujo que ve la compañía: tu decisión es el paso final.",
          },
        ],
        callouts: [
          {
            variant: "warning",
            text: "La decisión es final y queda en el historial del trámite; la compañía recibe correo con el resultado. La ventana de revocatoria se ajusta en Administración → Configuración.",
          },
        ],
      },
    ],
  },
  {
    slug: "2-ot/10-mandatos",
    title: "Mandatos y mandatarios del organismo",
    audience: "Organismo de Tránsito",
    sectionId: "ot",
    keywords: [
      "mandatos",
      "mandatario",
      "mandatarios",
      "contrato de mandato",
      "mandatario general",
      "tipo de firma",
      "vigencia del mandatario",
      "por vencer",
      "identidad vencida",
      "valida hasta",
      "aviso de vencimiento",
      "empresas que radican",
      "compañías activas",
      "ver firma",
      "vista previa de la firma",
      "registrar mandatario",
    ],
    summary: "Quién firma el contrato de mandato ante tu organismo y cómo se configura desde el hub.",
    blocks: [
      {
        id: "concepto",
        title: "1. Mandante y mandatario",
        paragraphs: [
          "En cada trámite el mandante (vendedor o radicador) otorga poder y el mandatario lo recibe para gestionar ante el organismo por cuenta de la compañía gestora. El mandante sale de los actores del trámite; el mandatario sí se configura.",
        ],
      },
      {
        id: "hub",
        title: "2. Pestaña Mandatos del hub",
        paragraphs: [
          "Administración → Mandatos se organiza en dos pestañas: «Mandatarios» (la que abre por defecto, con el número de personas) y «Compañías». En cada fila, todas las opciones están dentro de un único botón «Acciones»: pulsa para ver el menú (Editar, Reenviar validación, Desactivar o Reactivar, Eliminar, Ver firma). Las opciones de desactivar y eliminar salen en naranja.",
        ],
        bullets: [
          "Pestaña «Mandatarios» · Mandatario general del organismo: una tarjeta destacada arriba con el nombre, el documento, el modelo, la vigencia, la validación y la forma de firma de quien firma por defecto cuando la compañía no tiene uno propio. «Cambiar mandatario» elige a otra de las personas del organismo, y su botón «Acciones» permite editarla, desactivarla o ver su firma. Arriba a la derecha, «Nuevo mandatario» (solo Admin OT) registra a otra persona en este organismo. Encima de las pestañas se lee «Formato de contrato» con el nombre vigente del catálogo (el que el Super Admin editó); si el catálogo no carga, se muestra el código guardado.",
          "Pestaña «Mandatarios» · Otros mandatarios del organismo: debajo de la tarjeta, las demás personas habilitadas para firmar mandatos ante tu OT, con su modelo (Persona natural, Persona jurídica o Formato en blanco), su tipo de firma (baúl de firmas o validación de identidad), el estado de su validación de identidad («Pendiente de validación», «En curso», «Aprobada» con «Válida hasta DD/MM/AAAA» si la vigencia es por rango, «Identidad vencida» o «Enlace vencido») y una etiqueta de vigencia: verde «Vigente», naranja «Por vencer» (faltan 7 días o menos), rojo «Vencido», rojo «Inactivo» y azul «Aún no vigente» cuando el rango todavía no empieza. La etiqueta siempre lleva el estado escrito, no depende del color. Persona jurídica y Formato en blanco no tienen vigencia: muestran un guion. Con el icono «Reenviar validación» (Admin OT) vuelves a enviar el enlace a un mandatario con validación de identidad que aún no la tiene aprobada; la ficha también lo ofrece y muestra el estado. Los mandatarios de una compañía muestran «Este mandatario es de una compañía y lo gestiona la compañía.». Con el lápiz editas un mandatario (Admin OT); el Operador OT no ve esa acción. Con los iconos de desactivar (o reactivar) y eliminar das de baja a un mandatario: antes se te muestra qué compañías y defaults quedarían sin mandatario y cuántos trámites radicados sin aprobar se reasignan con la prelación; si no queda nadie, decides tú al aprobar. Eliminar conserva el historial, y reactivar no desplaza al mandatario vigente. El botón «Ver firma» (solo en Persona natural) abre una vista previa de la firma registrada, para comprobar cuál quedará estampada antes de usarla en un mandato. La firma física ya no existe. Un mandatario eliminado no aparece en la lista.",
          "Pestaña «Mandatarios» · Compañías con Mandatario de FLIT: si FLIT asignó su mandatario a compañías que atiendes, se listan arriba con la compañía, la persona, su validación de identidad y quién firma. Es de solo lectura. Mientras la validación no esté aprobada y vigente dice «Aún no firma» y quién sigue firmando; en un mandato institucional o abierto no reemplaza a nadie. Si no hay asignaciones no se muestra el bloque, y si la consulta falla puedes pulsar «Reintentar».",
          "Vencimiento de la identidad del mandatario: si firma con validación de identidad y su vigencia es un rango de fechas, la identidad aprobada vale hasta el último día del rango (incluido). Al día siguiente la etiqueta pasa a «Identidad vencida» (amarillo) con «Venció el DD/MM/AAAA. Amplía el rango de vigencia para que vuelva a contar.». Para recuperarla no se pide otra validación: edita al mandatario y amplía la fecha fin. Si la vigencia es Fija, la identidad no vence. Con la identidad aprobada, vigente o vencida, no aparece «Reenviar validación». En la vista previa de la firma, «Identidad vigente hasta» muestra la fecha fin del rango. Desde 5 días antes del fin, el mandatario recibe un correo diario al correo de su validación avisando la fecha de vencimiento (el último día dice que vence hoy); los avisos se detienen si amplías el rango, lo pasas a Fija o lo desactivas.",
          "Pestaña «Compañías»: aquí ves todas las compañías activas, también las que aún no te han radicado ningún trámite. Busca por nombre o NIT (mínimo 2 caracteres), cambia las «Filas por página» y revisa qué mandatario aplica por defecto a cada una; «Sin definir» significa que aún no tiene. «Sin mandatario» (en naranja) indica que la compañía no tiene ningún mandatario activo en el organismo (ni propio ni general): asígnale uno de los mandatarios del organismo o pídele a la compañía que registre el suyo, para que sus trámites puedan radicarse. Solo se muestran nombre y NIT. La bandeja de trámites y las métricas no cambian: siguen mostrando solo las compañías que te radican.",
          "Asignar un mandatario a una compañía: en «Editar mandatario», la tabla «Tipo de mandatario por compañía» tiene la columna «Mandatario del organismo». Ahí eliges, para cada compañía, uno de los mandatarios de tu organismo: firma los trámites de esa compañía antes que el mandatario propio de la compañía y que el mandatario general. La lista solo muestra mandatarios del organismo; «Sin asignar» deja que firme el propio de la compañía o, si no tiene, el general. Si una compañía tenía asignado antes un mandatario suyo, se ve marcado «(de la compañía)» para que puedas cambiarlo.",
        ],
        callouts: [
          {
            variant: "info",
            text: "La redacción del contrato (plantilla, unión temporal, NIT, sigla) y el tipo de mandato por compañía los define el equipo FLIT en Plataforma → Mandatos; aquí ves y ajustas los firmantes.",
          },
        ],
      },
      {
        id: "registrar",
        title: "3. Registrar un mandatario",
        paragraphs: [
          "Solo el administrador del organismo (Admin OT) puede registrar mandatarios; el Operador OT no ve el botón.",
        ],
        bullets: [
          "En la pestaña «Mandatarios», pulsa «Nuevo mandatario». El organismo queda fijo: es el tuyo. El Super Admin llega al mismo lugar desde Plataforma → Mandatos → Configuración por organismo → Acciones → «Mandatarios del organismo». También puedes registrarlo desde la tarjeta del mandatario general («Editar mandatario» → «Registrar mandatario»). Todos los mandatarios que registras son del organismo: el OT no registra ni gestiona mandatarios de las compañías, que los registra cada compañía.",
          "Elige el modelo: Persona natural (nombre completo, tipo y número de documento, correo opcional, forma de firma y vigencia), Persona jurídica (nombre y NIT de la entidad) o Formato en blanco (sin datos: el sistema solo entrega el PDF sin firma).",
          "En Persona natural elige la forma de firma: Baúl de firmas o Validación de identidad. Con Baúl de firmas, el mandatario de tu organismo usa el baúl de firmas del propio OT: elige su firma vigente o, si no tiene, captúrala ahí mismo con «Capturar firma» (trazo, código hash y vigencia). Luego la vigencia: Fija, o Rango de fechas con inicio y fin (el fin no puede ser anterior al inicio).",
          "Compañías asociadas (opcional): ves la lista completa de compañías de FLIT, sin páginas; escribe parte del nombre o del NIT para filtrarla, marca las compañías a las que también aplica el mandatario (quedan como chips arriba, con contador y una «x» para quitarlas) y usa «Seleccionar las filtradas» o «Limpiar» para marcar o quitar varias de una vez. Solo se muestran nombre y NIT. Si no marcas ninguna, el mandatario queda en el organismo y puedes asignarlo después. Si una compañía no se puede asociar (por ejemplo, está inactiva), el formulario te dice el motivo junto a ella y conservas lo escrito.",
          "El correo es obligatorio: ahí enviamos el enlace para que la persona valide su identidad (si eliges Validación de identidad, al guardar; el formulario lo avisa). Pulsa «Guardar». Verás el aviso «Mandatario registrado» y la persona queda lista para elegirla como mandatario general o para asignarla a una compañía.",
        ],
        callouts: [
          {
            variant: "info",
            text: "Los mandatarios de una compañía aparecen en «Otros mandatarios del organismo» para que sepas quién firma, pero sin acciones de editar, desactivar, eliminar ni reenviar validación: los gestiona la compañía. Si intentas una de esas acciones, el sistema te lo indica.",
          },
          {
            variant: "info",
            text: "Si la empresa ya tiene un mandatario en tu organismo, el formulario te lo avisa y no guarda un segundo. Si te aparece un mensaje de falta de permiso, tu rol no puede registrar mandatarios: pídeselo al Admin OT.",
          },
        ],
      },
      {
        id: "aprobacion",
        title: "4. Al aprobar un trámite",
        paragraphs: [
          "Si hay varios mandatarios posibles y el sistema no puede decidir solo, al aprobar verás «Elegir mandatario del mandato». La lista muestra únicamente a los mandatarios válidos para ese trámite, con su nombre y su forma de firma (Baúl de firmas o Validación de identidad): activos, dentro de su vigencia y con la firma o la validación de identidad al día. Quienes no cumplen no aparecen. Elige uno y pulsa «Aprobar con este mandatario».",
          "Si no hay ningún mandatario válido, el diálogo te lo explica («No hay mandatarios válidos para aprobar este trámite») y no te deja aprobar. Registra uno en «Mandatos y mandatarios» del organismo (lo hace el Admin OT) o renueva la firma o la validación de identidad del existente, y vuelve a aprobar.",
          "Si el mandatario elegido necesita una validación de identidad vigente o su firma en el baúl para firmar, el aviso te lo indica; la validación se reenvía desde la ficha del mandatario con «Reenviar validación».",
        ],
      },
    ],
  },
  {
    slug: "2-ot/11-validar-impronta",
    title: "Validar impronta",
    audience: "Organismo de Tránsito",
    sectionId: "ot",
    keywords: [
      "impronta",
      "validar impronta",
      "firma digital",
      "improntas firmadas",
      "hash",
      "bitacora",
      "historial",
      "verificar impronta",
    ],
    summary: "Consultar las improntas firmadas de una placa y verificar que una firma digital corresponde a la impronta.",
    blocks: [
      {
        id: "consultar",
        title: "1. Consultar improntas firmadas por placa",
        paragraphs: [
          "Administración → Validar impronta. Escribe la placa y pulsa Consultar: verás las improntas firmadas digitalmente para esa placa, con su hash de documento, la fecha de firma y si fue reemplazada después de firmarse (en ese caso la firma que ves es la histórica). Desde cada fila puedes abrir el PDF de la impronta con «Ver PDF» o abrir «Historial» para ver la bitácora completa de validaciones hechas sobre esa impronta.",
        ],
      },
      {
        id: "validar",
        title: "2. Validar una firma digital",
        paragraphs: [
          "Con «Validar firma» pega la firma digital (Base64) que te entregaron y pulsa «Validar firma digital». El resultado es inequívoco: «La firma corresponde a esta impronta» o «La firma no corresponde a esta impronta». Cada validación queda en la bitácora de la impronta, con resultado y fecha, visible después desde «Historial».",
        ],
        callouts: [
          {
            variant: "tip",
            text: "El sello de tiempo de la impronta conserva los segundos por exigencia normativa; es la única fecha de la plataforma que los muestra.",
          },
        ],
      },
    ],
  },
  {
    slug: "2-ot/12-configuracion",
    title: "Configuración del organismo",
    audience: "Super Admin",
    sectionId: "ot",
    keywords: [
      "configuracion",
      "configuracion ot",
      "ventana de revocatoria",
      "dias habiles",
      "modo de operacion",
      "quipux",
      "solo lectura",
      "feature flags",
      "super admin",
      "exclusivo flit",
      "llaves operativas",
    ],
    summary: "Modo de operación (FLIT o Quipux), ventana de revocatoria en días hábiles y llaves operativas de un organismo. Hoy es exclusiva del equipo FLIT.",
    blocks: [
      {
        id: "modo",
        title: "1. Modo de operación",
        paragraphs: [
          "Esta configuración la administra el equipo FLIT (Super Admin); el organismo de tránsito no la edita, solo ve su efecto en su bandeja del hub. Un usuario del organismo que entre por URL directa a Configuración recibe acceso denegado.",
          "Administración → Configuración, dentro del hub del organismo que administras. Un organismo puede operar su consola en FLIT (aprueba y rechaza en la bandeja) o en solo lectura porque decide dentro de Quipux: en modo Quipux, el organismo ve su bandeja pero no puede aprobar ni rechazar desde ahí. El modo Quipux no afecta la radicación de las compañías: solo dónde se toma la decisión. El cambio aplica en caliente, sin reinicio.",
        ],
      },
      {
        id: "ventana",
        title: "2. Ventana de revocatoria",
        paragraphs: [
          "Días hábiles, contados desde la aprobación, durante los cuales una compañía puede solicitar la revocatoria de un trámite aprobado ante ese organismo. Déjala vacía para no limitar. Vencida la ventana, el botón «Solicitar revocatoria» del gestor se deshabilita con ese motivo.",
        ],
      },
      {
        id: "flags",
        title: "3. Llaves operativas del organismo",
        paragraphs: [
          "Interruptores de comportamiento propios del organismo (por ejemplo, exigencias en la decisión). Se activan y desactivan aquí y quedan registrados; documenta el motivo antes de cambiar una llave que no reconozcas, porque el organismo la siente en su bandeja sin saber que cambió.",
        ],
      },
    ],
  },
  {
    slug: "2-ot/14-portal-persona-natural",
    title: "Portal Persona Natural del organismo: reportes, cobro, diseño y dominios",
    audience: "Organismo de Tránsito",
    sectionId: "ot",
    keywords: [
      "portal persona natural",
      "punto de atencion",
      "marca blanca",
      "logo del portal",
      "colores del portal",
      "banner del portal",
      "banners del portal",
      "varios banners",
      "publicar diseno",
      "retirar diseno",
      "precios del portal",
      "medios de pago",
      "pasarela de pago",
      "pin en caja",
      "valor del tramite",
      "valor de la gestion",
      "reportes del portal",
      "descargar excel portal",
      "dominio propio",
      "varios dominios",
      "dominio principal",
      "comprobar dominio",
      "registros dns",
      "enlace y qr",
      "caja",
      "usuarios de caja",
      "cobros de caja",
      "anular cobro",
    ],
    summary:
      "Cómo el organismo administra su portal de Persona Natural: ve los trámites que llegan por él, define qué se cobra, maneja su caja, le pone su marca y lo publica en sus propios dominios.",
    blocks: [
      {
        id: "entrada",
        title: "1. Dónde está",
        paragraphs: [
          "En el hub del organismo, la pestaña «Portal Persona Natural» tiene cuatro secciones: «Reportes», «Cobro», «Caja» y «Diseño». La ve el administrador del organismo, que solo trabaja con su propio organismo. El Super Admin entra al hub del organismo que necesite y ve lo mismo.",
          "Los cambios de cobro, de diseño publicado y de dominios llegan al portal sin pasos adicionales: quien lo abra después del cambio ya lo ve. Un trámite ya radicado conserva el valor con el que se radicó.",
        ],
      },
      {
        id: "reportes",
        title: "2. Reportes",
        paragraphs: [
          "«Trámites del portal Persona Natural» lista los trámites que llegaron por el portal de tu organismo, con su canal, tipo de trámite, radicado, estado, fecha en que cayó, modalidad, valor del trámite y valor de la gestión. Solo ves los de tu organismo.",
          "Filtra por los campos de la barra y descarga el resultado en Excel: el archivo trae las mismas filas y columnas que ves en pantalla. Si nada coincide, verás «No hay trámites del portal en FLIT 2.0 con esos filtros.».",
        ],
      },
      {
        id: "cobro",
        title: "3. Cobro: medios de pago y precios",
        paragraphs: [
          "La subpestaña «Cobro» tiene dos pasos, que ves como pestañas: «1 · Precios» (cuánto cuesta cada trámite) y «2 · Medios de pago» (en qué medio se cobra). Empieza por el paso 1 y sigue con el 2; solo ves una tabla a la vez.",
          "«Medios de pago» (paso 2) muestra una tarjeta por medio («Pasarela de pago» y «PIN en caja») con su interruptor y cuántos trámites se ofrecen. Debajo, cada trámite tiene una fila con su «Valor del trámite» y su «Valor de la gestión», que son los mismos en todos los medios y se definen en Precios. Al lado, por cada medio, eliges si cada valor se cobra y ves el total de ese medio y si «Se ofrece» en el portal. El total no incluye el envío ni las transformaciones, que se suman cuando aplican.",
          "«Precios» (paso 1) muestra lo que paga la persona por cada trámite en tu organismo. Un valor marcado «Valor general» lo define FLIT para todos los organismos y no se edita aquí. Si registras un precio propio, ese tiene prioridad sobre el general.",
        ],
        bullets: [
          "Ofrecer o quitar un medio: usa el interruptor de su tarjeta, que cambia entre «Activado» y «Desactivado». Apagado, la persona no lo ve, y puedes dejar listos sus valores para cuando lo enciendas.",
          "Dejar de cobrar un valor en un medio: apaga su interruptor en la columna de ese medio; pasa a «No se cobra» solo ahí. Si apagas los dos, el aviso dice que ese medio no se ofrecerá para ese trámite.",
          "Cambiar el tiempo para anular un cobro de caja: debajo de las dos tarjetas de medios está la franja «Anulación de cobros en caja», con el campo «Tiempo para anular» (en minutos; se habilita si «PIN en caja» está activado). Escribe un número entero entre 0 y el máximo que indica el mensaje (hasta 60) y pulsa «Guardar» (se habilita cuando cambias el valor). Mientras corre ese tiempo, el administrador del organismo puede anular el cobro; después, el trámite se envía al organismo. Si no lo has cambiado, verás «Valor por defecto» (15 minutos). Con 0, el trámite se envía en el momento de cobrar y el cobro ya no se puede anular. El cambio aplica solo a los cobros nuevos, no a los que ya se hicieron. Con «Ver historial» ves quién cambió el tiempo, cuándo y de cuántos minutos a cuántos. Lo cambian el administrador del organismo y el Super Admin; la persona de caja no ve este campo.",
          "Encender un valor sin monto: no se guarda. Junto a ese valor aparece «Definir precio», que abre el formulario del trámite en Precios; al guardar o cerrar, vuelves a Medios de pago con el monto ya cargado.",
        ],
        callouts: [
          {
            variant: "info",
            text: "El valor de la gestión (servicio FLIT y envío) solo lo cambia el superadministrador de FLIT.",
          },
        ],
      },
      {
        id: "caja",
        title: "4. Caja: usuarios y cobros",
        paragraphs: [
          "En el punto, la persona paga en la caja de tu organismo con el ID de su trámite. La pestaña «Caja» tiene dos partes: «Usuarios de caja», para decidir quién cobra, y «Cobros de caja», para revisar lo cobrado y corregir errores.",
          "Un usuario de caja entra a FLIT 2 con su correo y su contraseña y solo ve el módulo «Caja» del menú: no ve los demás módulos ni los trámites de otros organismos. Tú, como administrador, también ves «Caja» en el menú y puedes cobrar desde ahí. Crea un usuario por cada persona que cobra, así queda registrado quién hizo cada cobro.",
        ],
        bullets: [
          "Crear un usuario de caja: pulsa «Crear usuario», escribe el nombre y el correo y guarda. Le llega una invitación para definir su contraseña; mientras no la use, aparece como «Invitación pendiente» y puedes reenviarla desde «Acciones».",
          "Desactivar o reactivar: en «Acciones» de la fila. Un usuario desactivado ya no puede cobrar desde su siguiente intento.",
          "Ver los cobros: «Cobros de caja» muestra los del día elegido con el ID, el valor, el medio, la hora y quién cobró, y el total del día sin contar los anulados.",
          "Anular un cobro hecho por error: en «Acciones», «Anular», escribe el motivo (entre 10 y 300 caracteres) y confirma. Solo se puede durante los 15 minutos siguientes al cobro, antes de que el trámite pase a FLIT 2; después, la opción aparece deshabilitada con el motivo. El trámite anulado vuelve a quedar pendiente de pago. La devolución del dinero, si aplica, se hace por fuera de la plataforma.",
        ],
        callouts: [
          {
            variant: "info",
            text: "Si la caja no está habilitada para tu organismo, la pestaña lo indica. Pide al administrador de FLIT que la habilite.",
          },
        ],
      },
      {
        id: "diseno",
        title: "5. Diseño: tu marca en el portal",
        paragraphs: [
          "Aquí le pones al portal el nombre, el logo, los banners y los colores de tu organismo. La vista previa muestra cómo quedará. Lo que cambias se guarda como borrador y la persona no lo ve hasta que lo publiques.",
        ],
        bullets: [
          "Colores: elige el principal y el secundario. Si con ellos el portal no se leería bien, un mensaje lo dice y no deja publicar; «Ajustar automáticamente» los corrige por ti.",
          "Logo: cárgalo desde su recuadro, donde se indican los formatos y el tamaño máximo. Es opcional.",
          "Banners: es el banner principal que ve la persona arriba de tu portal; si agregas varios, rotan como carrusel. Puedes tener hasta 6. Usa «Agregar banner», elige el archivo (PNG, JPEG o WebP, máximo 2 MB cada uno) y escribe el texto alternativo, que describe el banner para quien no puede verlo. El enlace es opcional y debe empezar por http:// o https://. Tamaño recomendado: 1600 × 366 px (proporción cercana a 4,4:1); deja lo importante en el 80 % central porque en pantallas angostas se recortan los lados. Si la proporción es muy distinta, te avisamos, pero puedes subirlo igual.",
          "Orden y cambios de los banners: en el botón «Acciones» de cada banner puedes editarlo, subirlo, bajarlo o quitarlo (pide confirmación). Si no hay banners, el portal usa el banner de FLIT. Estos cambios van al borrador y se ven en el portal cuando publiques.",
          "Carrusel de imágenes: se muestra en la columna derecha del portal, en lugar de «Servicios Adicionales». Puedes tener hasta 6 imágenes. Usa «Agregar imagen», elige el archivo (JPG, PNG o WebP, máximo 512 KB) y escribe el texto alternativo, que describe la imagen para quien no puede verla. El enlace es opcional y debe empezar por http:// o https://. Tamaño recomendado: 900 × 600 px (proporción 3:2); deja lo importante en el 80 % central porque en pantallas angostas se recortan los lados.",
          "Orden y cambios del carrusel: en el botón «Acciones» de cada imagen puedes editarla, subirla, bajarla o quitarla (pide confirmación). Si no hay imágenes, el portal muestra los servicios de siempre. Estos cambios van al borrador y se ven en el portal cuando publicas.",
          "Publicar: el portal muestra tu marca desde la siguiente carga. La vista previa y la confirmación de publicar solo dicen que se usa lo de FLIT para lo que te falte (logo o banners).",
          "Retirar: el portal vuelve a la marca FLIT y tu borrador se conserva para publicarlo otra vez.",
        ],
        callouts: [
          {
            variant: "warning",
            title: "Si otra persona editó al mismo tiempo",
            text: "El borrador no se guarda sobre el cambio de la otra persona. Vuelve a cargar la pantalla y aplica de nuevo tus cambios.",
          },
        ],
      },
      {
        id: "dominios",
        title: "6. Dominios del organismo",
        paragraphs: [
          "En «Diseño» también están los dominios: las direcciones web propias por las que se abre tu portal. Un organismo puede tener varios, hasta 10, y todos llevan al mismo portal. Por estas direcciones solo se abre el portal: no hay inicio de sesión de FLIT.",
          "Cada dominio tiene su propio estado. Si uno falla, los demás siguen funcionando. Uno de los activos es el principal: el enlace y el QR del punto usan ese.",
        ],
        bullets: [
          "Agregar un dominio: escribe la dirección y regístrala. Queda pendiente de comprobación y la pantalla muestra los registros DNS que debes crear con tu proveedor del dominio.",
          "Comprobar: cuando crees los registros, pulsa «Comprobar ahora». Si no se puede confirmar, verás el motivo y podrás intentarlo de nuevo.",
          "Principal: el primero que se activa queda como principal. Para cambiarlo, usa «Hacer principal» en otro dominio activo.",
          "Retirar: pulsa «Retirar» y confirma. El portal sigue en tus otros dominios y en el enlace del punto. Si retiras el principal, otro dominio activo toma su lugar.",
        ],
        callouts: [
          {
            variant: "tip",
            text: "Si no tienes ningún dominio activo, el portal sigue disponible en el enlace del punto de atención.",
          },
        ],
      },
    ],
  },
  {
    slug: "2-ot/15-portal-de-caja",
    title: "Caja: cobrar un trámite del punto desde FLIT 2.0",
    audience: "Organismo de Tránsito",
    sectionId: "ot",
    keywords: [
      "caja",
      "modulo caja",
      "portal de caja",
      "caja del organismo",
      "usuario de caja",
      "cobrar tramite",
      "id del tramite",
      "confirmar cobro",
      "pago registrado",
      "prefactura",
      "cobros del dia",
      "anular cobro",
      "este tramite ya fue pagado",
      "no encontramos ese tramite",
      "la caja no esta habilitada",
    ],
    summary:
      "Cómo el organismo cobra desde FLIT 2.0 un trámite que la persona inició en el punto: quién entra, qué ve, cómo cobra, cómo revisa los cobros del día y cómo anula el administrador del organismo.",
    blocks: [
      {
        id: "entrar",
        title: "1. Quién entra y qué ve",
        paragraphs: [
          "En el menú de abajo, «Administración» tiene «Portal Persona Natural», que se despliega en cuatro opciones: Reportes, Cobro, Caja y Diseño. La caja está en Administración → Portal Persona Natural → Caja, con tres pestañas: «Cobrar», «Cobros del día» y «Usuarios de caja». No es un ítem aparte del menú ni un portal distinto: la persona de caja entra a FLIT 2.0 por el inicio de sesión de siempre, con el correo y la contraseña de su usuario. El administrador del organismo la crea en la subpestaña «Usuarios de caja» y le llega una invitación para definir su contraseña.",
          "Si tu único rol es el de caja, el menú muestra solo Administración → Portal Persona Natural → Caja y al entrar a FLIT 2.0 llegas directo a ella, con las pestañas «Cobrar» y «Cobros del día»: no ves Reportes, Cobro ni Diseño, ni «Usuarios de caja». El administrador del organismo ve las tres subpestañas y, en «Cobros del día», puede elegir el día y anular. El Super Admin entra al organismo que elija y administra «Usuarios de caja» y «Cobros de caja» (con anulación); no cobra.",
        ],
        callouts: [
          {
            variant: "info",
            text: "Si ves «La caja no está habilitada para tu organismo», pide al administrador de FLIT que la habilite.",
          },
        ],
      },
      {
        id: "cobrar",
        title: "2. Cobrar un trámite",
        paragraphs: ["En la subpestaña «Cobrar», cada cobro se hace con el ID del trámite que la persona generó en el punto. Sigue estos pasos:"],
        bullets: [
          "Escribe el ID que te muestra la persona (por ejemplo PN-2026-000123) y pulsa «Buscar».",
          "Revisa el tipo de trámite, lo que se paga y el total. El total no se puede cambiar: es el que calcula la plataforma en ese momento.",
          "Elige el medio con que pagó: efectivo, datáfono, transferencia u otro (en «Otro», escribe cuál).",
          "Si tienes la prefactura, adjúntala (PDF, JPG o PNG de hasta 5 MB). Es opcional.",
          "Pulsa «Confirmar cobro». Verás «Pago registrado.» y la pantalla de la persona pasa sola al cierre. Para seguir, pulsa «Cobrar otro trámite».",
        ],
        callouts: [
          {
            variant: "warning",
            title: "Si el total cambió",
            text: "Si el precio cambió desde que buscaste el trámite, la pantalla muestra el total nuevo y te pide confirmar otra vez. Cobra siempre el total que muestra la pantalla.",
          },
        ],
      },
      {
        id: "mensajes",
        title: "3. Mensajes frecuentes",
        paragraphs: ["Si la búsqueda no deja cobrar, la pantalla dice por qué:"],
        bullets: [
          "«No encontramos ese trámite.»: revisa el ID con la persona.",
          "«Este trámite ya fue pagado.» (en amarillo): no lo cobres otra vez.",
          "«Este trámite no es de este organismo.»: la persona debe pagar en el organismo donde lo inició.",
          "«El pago en caja de este trámite venció.»: el ID vale solo el día en que se generó; la persona debe generarlo de nuevo en el punto.",
          "«Este trámite no tiene el pago en caja habilitado.»: el trámite no se paga en caja.",
          "«Demasiadas búsquedas sin resultado. Espere N minutos.»: si buscas varios ID que no existen seguidos, la caja se bloquea unos minutos por seguridad y te dice cuánto esperar.",
        ],
      },
      {
        id: "cobros-dia",
        title: "4. Cobros del día y anulaciones",
        paragraphs: [
          "La subpestaña «Cobros del día» lista lo que se cobró en tu organismo, con el ID, el valor, el medio, la fecha y hora, quién cobró y el estado, y el total del día. Los cobros anulados aparecen marcados y tachados, y no suman al total. La tabla se pagina de 10, 20, 30 o 50 filas.",
          "El administrador del organismo puede elegir otro día y anular un cobro hecho por error: en «Acciones», «Anular», escribe el motivo (entre 10 y 300 caracteres) y confirma. Un cobro se puede anular solo durante un tiempo después de cobrarlo: mientras corre, el cobro dice «Anulable hasta» con la hora (por ejemplo, «Anulable hasta 9:41 p. m.»); cuando esa hora pasa, la opción «Anular» desaparece y el trámite se envía al organismo. Ese tiempo lo define el administrador del organismo en Cobro → Medios de pago (15 minutos si no lo cambia). Si el cobro ya no se puede anular porque el trámite ya llegó a FLIT 2.0, la opción aparece deshabilitada con su motivo. La devolución del dinero, si aplica, se hace por fuera de la plataforma.",
          "Si eres de caja y te equivocaste en un cobro, avisa al administrador de tu organismo: solo él puede anularlo.",
        ],
      },
    ],
  },
];

