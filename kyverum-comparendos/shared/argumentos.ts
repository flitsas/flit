/**
 * Argumentos de un derecho de petición contra comparendos: cuál aplica a cada comparendo según sus datos
 * (antigüedad, si fue detectado por medios tecnológicos, si tiene resolución o cobro coactivo) y qué se pide con él.
 * La condición de cada argumento es objetiva y se calcula igual en la pantalla, en el servidor y en el documento.
 */
export type DatosComparendo = {
  /** Fecha de la infracción, AAAA-MM-DD. */
  fecha: string | null;
  codigo: string | null;
  /** Detectado por medios tecnológicos (fotodetección). `null` si no se sabe. */
  electronico: boolean | null;
  resolucion: string | null;
  fechaResolucion: string | null;
  coactivo: string | null;
  fechaCoactivo: string | null;
  /** Resultado del cruce con el registro de ubicaciones autorizadas, cuando el registro no muestra autorización. */
  autorizacion?: string | null;
};

export type Argumento = {
  id: string;
  /** Letra con la que se marca en el anexo del documento. */
  letra: string;
  corto: string;
  titulo: string;
  norma: string;
  /** Cuándo aplica, en una línea, para la pantalla. */
  condicion: string;
  /** Fundamento, en párrafos, para el documento. */
  fundamento: string[];
  /** Lo que se pide a la autoridad con este argumento. */
  peticion: string;
  /** Documentos que se exigen a la autoridad para comprobarlo. */
  pruebas: string[];
  aplica: (item: DatosComparendo, hoy: Date) => boolean;
};

const DIA = 86_400_000;
/** Las fechas se toman a la medianoche de Bogotá: un plazo se cumple al empezar el día, no al mediodía. */
const fecha = (texto: string | null) => (texto ? new Date(`${texto}T00:00:00-05:00`) : null);
/** Años completos entre dos fechas. */
export function aniosEntre(desde: Date, hasta: Date): number {
  let anios = hasta.getFullYear() - desde.getFullYear();
  const aniversario = new Date(desde);
  aniversario.setFullYear(desde.getFullYear() + anios);
  if (aniversario.getTime() > hasta.getTime()) anios -= 1;
  return anios;
}
const pasaron = (desde: string | null, hasta: Date, anios: number) => {
  const inicio = fecha(desde);
  if (!inicio) return false;
  const limite = new Date(inicio);
  limite.setFullYear(inicio.getFullYear() + anios);
  return hasta.getTime() - limite.getTime() >= DIA;
};

/** Desde esta fecha el propietario tiene deberes propios sobre el vehículo (Ley 2161 de 2021, artículo 10). */
const LEY_2161 = "2021-11-26";
/** Desde esta fecha la caducidad es de un año; antes era de seis meses (Ley 1843 de 2017, artículo 11). */
const LEY_1843 = "2017-07-14";
/** Infracciones por las que el propietario responde aunque no conduzca: seguro obligatorio y revisión técnico-mecánica. */
const DEBER_DE_RESULTADO = ["D02", "C35"];
/** Infracciones por las que el propietario responde solo si se prueba su culpa: restricción, velocidad y semáforo. */
const CON_CULPA_PROBADA = ["C14", "C29", "D04"];
const codigo = (item: DatosComparendo) => (item.codigo ?? "").trim().toUpperCase();
const antes = (dia: string | null, limite: string) => Boolean(dia) && dia! < limite;
/** Plazo de caducidad vencido en la fecha de referencia. */
const caduco = (item: DatosComparendo, hasta: Date) => {
  if (!antes(item.fecha, LEY_1843)) return pasaron(item.fecha, hasta, 1);
  const inicio = fecha(item.fecha)!;
  const limite = new Date(inicio);
  limite.setMonth(inicio.getMonth() + 6);
  return hasta.getTime() - limite.getTime() >= DIA;
};
/** El mandamiento de pago se notificó dentro de los tres años siguientes al hecho. */
const mandamientoEnTermino = (item: DatosComparendo) => Boolean(item.coactivo && item.fechaCoactivo) && !pasaron(item.fecha, fecha(item.fechaCoactivo)!, 3);

export const ARGUMENTOS: Argumento[] = [
  {
    id: "prescripcion",
    letra: "A",
    corto: "Prescripción",
    titulo: "Prescripción de la sanción",
    norma: "Ley 769 de 2002, artículo 159",
    condicion: "Más de tres años desde la infracción sin mandamiento de pago notificado dentro de ese plazo",
    fundamento: [
      "El artículo 159 de la Ley 769 de 2002 dispone: «Las sanciones impuestas por infracciones a las normas de tránsito prescribirán en tres (3) años contados a partir de la ocurrencia del hecho; la prescripción deberá ser declarada de oficio y se interrumpirá con la notificación del mandamiento de pago. La autoridad de tránsito no podrá iniciar el cobro coactivo de sanciones respecto de las cuales se encuentren configurados los supuestos necesarios para declarar su prescripción».",
      "Respecto de los comparendos marcados con este argumento transcurrieron más de tres años desde la fecha de los hechos, y a la sociedad no le consta la notificación de un mandamiento de pago dentro de ese término. Configurado el supuesto legal, la autoridad debe declarar la prescripción de oficio y no puede iniciar ni continuar el cobro.",
    ],
    peticion: "Declarar la prescripción de la sanción, terminar cualquier actuación de cobro y levantar las medidas que se hubieren decretado.",
    pruebas: ["Copia del mandamiento de pago, de la citación para notificarlo y de la constancia o guía de su notificación, con la fecha en que se surtió.", "Acuerdos o facilidades de pago suscritos, si los hubiere."],
    aplica: (item, hoy) => pasaron(item.fecha, hoy, 3) && !mandamientoEnTermino(item),
  },
  {
    id: "prescripcion-cobro",
    letra: "B",
    corto: "Prescripción del cobro",
    titulo: "Prescripción posterior al mandamiento de pago",
    norma: "Ley 769 de 2002, artículo 159; Estatuto Tributario, artículo 818; Ley 1066 de 2006, artículo 5",
    condicion: "Más de tres años desde el mandamiento de pago sin que se haya hecho efectivo el cobro",
    fundamento: [
      "El artículo 159 de la Ley 769 de 2002 fija en tres años la prescripción de la sanción y señala que se interrumpe con la notificación del mandamiento de pago. Por remisión del artículo 5 de la Ley 1066 de 2006, el artículo 818 del Estatuto Tributario establece que el término interrumpido con el mandamiento de pago empieza a correr de nuevo desde el día siguiente a su notificación. Así lo aplicó la Sección Primera del Consejo de Estado en providencia del 11 de febrero de 2016 (radicación 11001-03-15-000-2015-03248-00).",
      "Respecto de los comparendos marcados con este argumento transcurrieron más de tres años desde el mandamiento de pago, sin pago, sin facilidad de pago vigente y sin que la obligación se haya hecho efectiva. La acción de cobro prescribió.",
    ],
    peticion: "Declarar la prescripción de la acción de cobro, terminar el proceso de cobro coactivo y levantar las medidas cautelares.",
    pruebas: ["Expediente completo del cobro coactivo: fecha de notificación del mandamiento de pago, actuaciones posteriores, facilidades de pago y autos de suspensión."],
    aplica: (item, hoy) => mandamientoEnTermino(item) && pasaron(item.fechaCoactivo, hoy, 3),
  },
  {
    id: "caducidad",
    letra: "C",
    corto: "Caducidad",
    titulo: "Caducidad de la acción contravencional",
    norma: "Ley 769 de 2002, artículo 161, modificado por el artículo 11 de la Ley 1843 de 2017",
    condicion: "Más de un año desde la infracción sin decisión sancionatoria dentro de ese plazo (seis meses si el hecho es anterior al 14 de julio de 2017)",
    fundamento: [
      "El artículo 161 de la Ley 769 de 2002, modificado por el artículo 11 de la Ley 1843 de 2017, establece: «La acción por contravención de las normas de tránsito, caduca al año (1), contado a partir de la ocurrencia de los hechos que dieron origen a ella. En consecuencia, durante este término se deberá decidir sobre la imposición de la sanción». Para los hechos ocurridos antes del 14 de julio de 2017 el término era de seis meses.",
      "Respecto de los comparendos marcados con este argumento el término venció sin que a la sociedad le conste una decisión sobre la imposición de la sanción proferida dentro de él. Vencido el plazo, la autoridad perdió la competencia para sancionar.",
    ],
    peticion: "Declarar la caducidad de la acción contravencional y archivar la actuación.",
    pruebas: ["Copia de la resolución que decidió sobre la sanción, con su fecha, el acta de la audiencia y la constancia de su notificación."],
    aplica: (item, hoy) => {
      if (!item.fecha || !caduco(item, hoy)) return false;
      if (item.resolucion && item.fechaResolucion) return caduco(item, fecha(item.fechaResolucion)!);
      return !item.resolucion;
    },
  },
  {
    id: "propietario",
    letra: "D",
    corto: "Propietario no infractor",
    titulo: "La sanción solo procede contra quien cometió la infracción",
    norma: "Ley 769 de 2002, artículos 129 (parágrafo 1) y 137; Corte Constitucional, sentencias C-530 de 2003 y C-038 de 2020",
    condicion: "Detectado por medios tecnológicos, sin conductor identificado, en una infracción por la que la ley no hace responsable al propietario",
    fundamento: [
      "El parágrafo 1 del artículo 129 de la Ley 769 de 2002 ordena: «Las multas no podrán ser impuestas a persona distinta de quien cometió la infracción». En la sentencia C-530 de 2003 la Corte Constitucional condicionó los artículos 129 y 137 a que el propietario solo sea llamado a descargos cuando existan elementos que permitan inferir que probablemente es el responsable, y a que la sanción solo se imponga «cuando aparezca plenamente comprobado que el citado es el infractor». En la sentencia C-038 de 2020 declaró inexequible el parágrafo 1 del artículo 8 de la Ley 1843 de 2017, que hacía solidariamente responsable al propietario, por desconocer el principio de responsabilidad personal; advirtió que la norma no exigía que la infracción le fuera personalmente imputable al propietario, «quien podría ser una persona jurídica».",
      "Los comparendos marcados con este argumento corresponden a conductas propias de quien conduce, respecto de las cuales ninguna norma hace responsable al propietario. Se dirigieron contra la sociedad por figurar como propietaria inscrita, sin que conste la identificación del conductor. La sociedad es una persona jurídica que no conduce los vehículos, y la carga de probar quién cometió la infracción corresponde a la autoridad.",
    ],
    peticion: "Exonerar a la sociedad y revocar la orden de comparendo y la sanción, por falta de imputación personal de la infracción.",
    pruebas: ["La prueba con la que la autoridad identificó al conductor del vehículo en la fecha y hora de los hechos.", "El acto por el cual se vinculó al propietario a la actuación y la motivación de la decisión sobre quién es el infractor."],
    aplica: item => item.electronico === true && (antes(item.fecha, LEY_2161) || ![...DEBER_DE_RESULTADO, ...CON_CULPA_PROBADA].includes(codigo(item))),
  },
  {
    id: "culpa",
    letra: "E",
    corto: "Culpa no probada",
    titulo: "No está probada la culpa del propietario",
    norma: "Ley 2161 de 2021, artículo 10, literales c, d y e; Corte Constitucional, sentencia C-321 de 2022",
    condicion: "Restricción de circulación, velocidad o semáforo detectados por medios tecnológicos: el propietario solo responde si se prueba su culpa",
    fundamento: [
      "El artículo 10 de la Ley 2161 de 2021 impone al propietario el deber de velar por que su vehículo circule por lugares y en horarios permitidos, sin exceder los límites de velocidad y respetando la luz roja del semáforo, y exige para sancionarlo «el cumplimiento estricto del procedimiento administrativo contravencional de tránsito». En la sentencia C-321 de 2022 la Corte Constitucional declaró exequibles esos literales «bajo el entendido que el propietario del vehículo podrá ser sancionado cuando, al interior del procedimiento administrativo sancionatorio, resulte probado que este, de manera culposa, incurrió en las infracciones de tránsito analizadas», y precisó que «la sanción al propietario no podrá imponerse de manera automática y por el sólo hecho de que se hubiese expedido un comparendo».",
      "Los comparendos marcados con este argumento se dirigieron contra la sociedad por su sola condición de propietaria. La sociedad es una persona jurídica que entregó la tenencia de los vehículos a terceros y no los conduce. En la actuación no obra prueba de que haya incumplido de manera culposa su deber de velar; sin esa prueba, que corresponde a la autoridad, la sanción no procede.",
    ],
    peticion: "Exonerar a la sociedad y revocar la sanción, por no estar probada su culpa dentro del procedimiento.",
    pruebas: ["La resolución sancionatoria, con la motivación sobre la culpa del propietario y las pruebas en que se funda."],
    aplica: item => item.electronico === true && !antes(item.fecha, LEY_2161) && CON_CULPA_PROBADA.includes(codigo(item)),
  },
  {
    id: "notificacion",
    letra: "F",
    corto: "Notificación",
    titulo: "Notificación de la orden de comparendo",
    norma: "Constitución, artículo 29; Ley 1843 de 2017, artículo 8; Ley 769 de 2002, artículos 136 (parágrafo 2) y 137; Resolución 20203040011245 de 2020, artículo 18; Ley 1437 de 2011, artículo 93",
    condicion: "Detectado por medios tecnológicos: la autoridad debe probar la validación, el envío y la entrega dentro de los plazos",
    fundamento: [
      "La orden de comparendo detectada por medios tecnológicos debe validarse a más tardar dentro de los diez días hábiles siguientes a los hechos (Resolución 20203040011245 de 2020, artículo 18) y enviarse, con sus soportes, «dentro de los tres (3) días hábiles siguientes a la validación del comparendo por parte de la autoridad» al propietario, a la última dirección registrada en el Registro Único Nacional de Tránsito; si allí no es posible ubicarlo, la autoridad «deberá hacer el proceso de notificación por aviso» (Ley 1843 de 2017, artículo 8). El artículo 137 de la Ley 769 de 2002 exige además que la prueba de la infracción acompañe al comparendo «como anexo necesario».",
      "A la sociedad no le consta haber recibido, en la dirección que tiene registrada, la orden de los comparendos marcados con este argumento ni sus soportes. Si la autoridad no acredita la validación, el envío y la entrega dentro de esos plazos, la actuación se adelantó sin que la sociedad pudiera ejercer su defensa, en contra del artículo 29 de la Constitución, y procede su revocatoria directa (Ley 1437 de 2011, artículo 93). En todo caso, conforme al parágrafo 2 del artículo 136 de la Ley 769 de 2002, cuando la orden no fue notificada o lo fue indebidamente, los términos para la reducción de la sanción corren desde la fecha de la notificación.",
    ],
    peticion: "Revocar directamente la actuación adelantada sin notificación en debida forma. En subsidio, tener por no iniciados los términos para comparecer y para acceder a la reducción de la sanción, y contarlos desde la notificación que se surta en debida forma.",
    pruebas: [
      "Copia de la orden de comparendo y de la evidencia de la infracción (fotografías o video).",
      "Constancia de la validación del comparendo, con su fecha y la identificación del agente de tránsito que la hizo.",
      "Guía o constancia de envío de la orden de comparendo, con la dirección de destino, la fecha de envío y el resultado de la entrega.",
      "Constancia de la dirección consultada en el Registro Único Nacional de Tránsito y, si la hubo, de la notificación por aviso.",
    ],
    aplica: item => item.electronico === true,
  },
  {
    id: "equipo",
    letra: "G",
    corto: "Autorización y señalización",
    titulo: "Autorización y señalización del equipo de detección",
    norma: "Ley 1843 de 2017, artículos 2 y 10; Resolución 20203040011245 de 2020, artículos 8, 11, 12 y 16",
    condicion: "Detectado por medios tecnológicos: el equipo debía estar autorizado y el sitio señalizado en la fecha de los hechos",
    fundamento: [
      "El artículo 2 de la Ley 1843 de 2017 exige que los sistemas automáticos, semiautomáticos y otros medios tecnológicos cuenten con autorización de la Agencia Nacional de Seguridad Vial, que tiene una duración de cinco años. El artículo 10 de la misma ley ordena instalar en la vía «señales visibles que informen que es una zona vigilada por cámaras o radar, localizadas antes de iniciar estas zonas». La Resolución 20203040011245 de 2020 condiciona la operación de cada equipo a la autorización, a la evidencia de la señalización instalada y al reporte de la fecha de inicio de operación.",
      "La autoridad no ha acreditado ante la sociedad que el equipo con el que se detectó cada una de las infracciones marcadas con este argumento tuviera autorización vigente para ese punto en la fecha de los hechos, ni que el sitio estuviera señalizado como lo exige la norma. Una evidencia obtenida con un equipo que no podía operar no puede sustentar una sanción.",
    ],
    peticion: "Revocar los comparendos respecto de los cuales no se acredite que el equipo estaba autorizado y el sitio señalizado en la fecha de los hechos.",
    pruebas: [
      "Acto de autorización del equipo para el punto exacto de la detección, con su vigencia y la fecha de inicio de operación reportada.",
      "Evidencia de la señalización instalada en el sitio en la fecha de los hechos.",
      "Tipo de dispositivo (fijo o móvil) y su ubicación exacta.",
    ],
    aplica: item => item.electronico === true,
  },
  {
    id: "calibracion",
    letra: "H",
    corto: "Calibración",
    titulo: "Calibración del medidor de velocidad",
    norma: "Ley 1843 de 2017, artículo 14; Resolución 20203040011245 de 2020, artículo 10",
    condicion: "Exceso de velocidad detectado por medios tecnológicos: el medidor debía tener calibración vigente",
    fundamento: [
      "El artículo 10 de la Resolución 20203040011245 de 2020 dispone que los sistemas vinculados a la medición de velocidad deben estar calibrados y que el certificado debe mantenerse vigente. El artículo 14 de la Ley 1843 de 2017 exige que los laboratorios demuestren la trazabilidad de los medidores de velocidad conforme a los patrones de referencia nacional definidos por el Instituto Nacional de Metrología.",
      "Los comparendos marcados con este argumento se fundan en una medición de velocidad. Sin el certificado de calibración vigente en la fecha de los hechos, la medición carece de la confiabilidad que la ley exige y no puede servir de prueba.",
    ],
    peticion: "Revocar los comparendos por exceso de velocidad respecto de los cuales no se acredite la calibración vigente del medidor en la fecha de los hechos.",
    pruebas: ["Certificado de calibración del medidor de velocidad vigente en la fecha de los hechos, con el laboratorio que lo expidió y el número de serie del equipo.", "Acto que fija el límite de velocidad del tramo y evidencia de su señalización."],
    aplica: item => item.electronico === true && codigo(item) === "C29",
  },
];

ARGUMENTOS.push({
  id: "sin-autorizacion",
  letra: "I",
  corto: "Sin ubicación autorizada",
  titulo: "El registro público no muestra una ubicación autorizada para el hecho",
  norma: "Ley 1843 de 2017, artículo 2; Ley 769 de 2002, artículo 158A; Resolución 20203040011245 de 2020, artículos 3, 5, 8 y 11",
  condicion: "Detectado por medios tecnológicos: en el registro público de ubicaciones autorizadas, la autoridad no tiene ninguna que cubra esa fecha y esa infracción",
  fundamento: [
    "El artículo 2 de la Ley 1843 de 2017 exige que todo sistema automático, semiautomático u otro medio tecnológico para la detección de presuntas infracciones cuente con autorización previa para el punto en el que opera. La Agencia Nacional de Seguridad Vial publica el registro de las ubicaciones autorizadas desde el 10 de diciembre de 2018, con la autoridad solicitante, la dirección, las infracciones que cada ubicación puede detectar y la vigencia de la autorización.",
    "Consultado ese registro a la fecha de este escrito, respecto de los comparendos marcados con este argumento ocurre una de tres situaciones: la autoridad no figura con ninguna ubicación autorizada; las que figuran no tenían autorización vigente en la fecha de los hechos; o ninguna de las vigentes en esa fecha estaba autorizada para detectar la infracción imputada. En cualquiera de los tres casos la detección se hizo sin que conste la autorización que la ley exige, y una evidencia obtenida así no puede sustentar una sanción.",
    "La Resolución 20203040011245 de 2020 solo exceptúa de esa autorización el «control en vía apoyado en dispositivo electrónico», que define como el procedimiento «realizado de manera directa por un agente de tránsito presente y visible en el sitio del evento» para «la elaboración en el sitio, de la orden de comparendo», y llama «detección electrónica» a aquella «en la cual no se entrega la orden de comparendo al presunto infractor en el lugar de los hechos y de forma inmediata». Los comparendos marcados con este argumento se expidieron a nombre de la sociedad propietaria, que es una persona jurídica, y no se entregaron a nadie en el sitio: son detección electrónica y requieren autorización.",
    "El artículo 158A de la Ley 769 de 2002, adicionado por el artículo 18 de la Ley 2251 de 2022, dispone que «Todas aquellas multas impuestas durante el período en el cual no se contó con la autorización, deberán ser revocadas de forma oficiosa por parte de la autoridad de tránsito y sin necesidad de la autorización expresa del afectado».",
    "Corresponde a la autoridad, que es quien impone la sanción, acreditar el acto de autorización de la ubicación exacta en la que se detectó cada infracción, vigente en la fecha de los hechos y expedido para esa conducta; o, si sostiene que se trató de control en vía, la presencia del agente y la elaboración y entrega de la orden de comparendo en el sitio. Si no lo acredita, procede la revocatoria directa de las actuaciones (Ley 1437 de 2011, artículo 93, numeral 1) y su retiro del SIMIT.",
  ],
  peticion: "Revocar directamente los comparendos detectados en ubicaciones que no figuran con autorización vigente para la fecha de los hechos y la infracción imputada.",
  pruebas: [
    "Acto de autorización de la ubicación exacta de la detección, con su código, su fecha de expedición, su vigencia y las infracciones que comprende.",
    "Constancia del inicio de operación reportado para esa ubicación.",
    "Si se alega control en vía apoyado en dispositivo electrónico: identificación y acto de nombramiento o contrato del agente que operó el dispositivo, constancia de su presencia en el sitio y copia de la orden de comparendo con la constancia de su entrega en el lugar de los hechos.",
    "Contrato o convenio con el tercero que suministra u opera el equipo, con su cláusula de remuneración.",
    "Soporte de la validación de cada comparendo: nombre, cargo y vínculo del funcionario que lo validó, y fecha de la validación.",
  ],
  aplica: item => item.electronico === true && Boolean(item.autorizacion),
});

ARGUMENTOS.push({
  id: "competencia",
  letra: "J",
  corto: "Acreditar competencia",
  titulo: "Acreditación de la competencia del organismo que impuso el comparendo",
  norma: "Ley 769 de 2002, artículos 3, 6 y 134; Ley 1843 de 2017, artículo 4; Ley 1310 de 2009, artículo 4",
  condicion: "Detectado por medios tecnológicos por una autoridad que no figura con ninguna ubicación autorizada en el registro público",
  fundamento: [
    "El artículo 134 de la Ley 769 de 2002 asigna el conocimiento de las infracciones a «los organismos de tránsito» dentro «del territorio de su jurisdicción», y el artículo 4 de la Ley 1843 de 2017 reserva la expedición y el recaudo de los comparendos a las autoridades de tránsito, sin que esa facultad pueda entregarse «ni por delegación ni mediante convenio a ninguna entidad de naturaleza privada».",
    "El artículo 4 de la Ley 1310 de 2009 atribuye el control en los municipios «donde no hayan organismos de tránsito» a los agentes del organismo departamental, y habla de organismos de tránsito «clasificado[s] por el Ministerio de Transporte». La autoridad que impuso los comparendos marcados con este argumento no figura con ninguna ubicación autorizada en el registro público de fotodetección.",
    "Para que la sociedad pueda ejercer su derecho de defensa, la autoridad debe exhibir el acto que la constituye como organismo o inspección de tránsito del municipio, su clasificación ante el Ministerio de Transporte, la fecha desde la cual ejerce esa función en el tramo de vía donde ocurrieron los hechos y el vínculo de quien validó cada comparendo.",
  ],
  peticion: "Acreditar, con copia de los documentos que se relacionan, la competencia territorial y funcional de la autoridad en la fecha y el lugar de los hechos.",
  pruebas: [
    "Acuerdo municipal o acto administrativo que crea el organismo, la secretaría o la inspección de tránsito del municipio, con su fecha de publicación.",
    "Acto de clasificación del organismo ante el Ministerio de Transporte y constancia de la fecha desde la cual opera como organismo de tránsito en el RUNT.",
    "Acto o convenio que define la jurisdicción frente al organismo de tránsito departamental y fecha desde la cual el municipio ejerce el control en ese tramo de vía.",
  ],
  aplica: item => item.electronico === true && item.autorizacion === "sin_registro",
});

export const ARGUMENTO: Record<string, Argumento> = Object.fromEntries(ARGUMENTOS.map(item => [item.id, item]));

/** Argumentos que aplican a un comparendo, en el orden del documento. */
export function argumentosDe(item: DatosComparendo, hoy: Date = new Date()): string[] {
  // Una fecha de infracción imposible (relleno de la fuente o futura) no sirve para contar plazos: se ignora.
  const dia = new Intl.DateTimeFormat("en-CA", { timeZone: "America/Bogota" }).format(hoy);
  const limpio = item.fecha && (item.fecha < "1990-01-01" || item.fecha > dia) ? { ...item, fecha: null } : item;
  return ARGUMENTOS.filter(argumento => argumento.aplica(limpio, hoy)).map(argumento => argumento.id);
}

/** Documentos que se piden siempre, apliquen o no los demás argumentos. */
export const DOCUMENTOS_BASE = [
  "Copia íntegra del expediente de cada comparendo relacionado en el anexo.",
  "Estado actual de cada comparendo y de la obligación que de él se derive.",
];

export const CANALES = ["Correo electrónico", "Ventanilla virtual", "Radicación presencial", "Correo certificado"] as const;

/** Sentido de la respuesta de la autoridad a un derecho de petición. */
export const SENTIDOS = { favorable: "Favorable", parcial: "Parcialmente favorable", desfavorable: "Desfavorable", sin_fondo: "Sin respuesta de fondo" } as const;
export type Sentido = keyof typeof SENTIDOS;
