using System.Globalization;
using System.Text.Json;
using Flit.Queries.Domain.Time;
using Flit.Tramites.Application.Documents;
using Flit.Tramites.Application.Identity;
using Flit.Tramites.Application.Storage;
using Flit.Tramites.Application.UseCases.Avaluos;
using Flit.Tramites.Application.UseCases.Consultations;
using Flit.Tramites.Application.UseCases.ConsolidadoLotes;
using Flit.Tramites.Domain.Documents;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Integration;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Catalog;
using Flit.Tramites.Domain.Tramites.Enums;
using Flit.Tramites.Domain.Tramites.Estados;
using Flit.Tramites.Domain.Tramites.Services;
using Flit.Tramites.Domain.Tramites.ValueObjects;
using Microsoft.Extensions.Logging;

namespace Flit.Tramites.Application.UseCases.ProcedureInstances;

/// <summary>Un documento generado (FUR / compraventa), referenciado al adjunto persistido.</summary>
public sealed record FurDocumentDto(Guid AttachmentId, string Tipo, string Filename, string Sha256);

/// <summary>
/// Bug #15224 — certificado (o carta) de identidad que correspondía y no se obtuvo. <paramref name="ConservaPrevio"/>: en el
/// expediente sigue el que ya estaba.
/// </summary>
public sealed record CertificadoPendiente(string Tipo, bool ConservaPrevio);

public sealed record GenerarFurResult(
    IReadOnlyList<FurDocumentDto> Documents, IReadOnlyList<CertificadoPendiente>? CertificadosPendientes = null);

/// <summary>
/// Genera el FUR (y, en traspaso, el contrato de compraventa) con los datos reales de la instancia.
/// <para><b>Validación de identidad</b> (HU #10463): ya NO bloquea la generación. Se resuelve la identidad
/// vigente PER-PERSONA (documento del actor, HU #10350) de las partes requeridas (traspaso: comprador +
/// vendedor; matrícula: comprador); si no está aprobada+vigente, el FUR se genera con el sello "NO FIRMADO"
/// en el espacio de firma y NO se emite el certificado de identidad. La RADICACIÓN sí sigue exigiendo
/// identidad (SubmitGate/#10459).</para>
/// El FUR/compraventa se generan vía <c>IFurDocumentGenerator</c> y se persisten como ADJUNTO
/// (<c>IAttachmentStorage</c> + fila en procedure_instance_attachments, tipo 'fur' / 'compraventa').
/// El <b>certificado de identidad</b> es el PDF REAL de Kyverum, descargado <i>best-effort</i>: si la
/// descarga falla se registra un warning y se OMITE (no bloquea el FUR ni emite mock).
/// Idempotente: re-generar reemplaza los adjuntos previos. Registra un evento <c>fur_generado</c>.
/// </summary>
public sealed class GenerarFurHandler(
    IProcedureInstanceRepository repo,
    IFurDocumentGenerator generator,
    IKyverumCertificateClient certClient,
    IRuesCertificateGenerator ruesGenerator,
    IRnmcCertificateGenerator rnmcGenerator,
    IProcedureInstancePrendaRepository prendaRepo,
    IAttachmentStorage storage,
    ILogger<GenerarFurHandler> logger,
    ISignatureVaultPolicy? vaultPolicy = null,
    ISolicitudVirtualGenerator? solicitudVirtualGenerator = null,
    IMandatoGenerator? mandatoGenerator = null,
    IMandateRequirementPolicy? mandatePolicy = null,
    IMandateSignerDirectory? mandateDirectory = null,
    ISoatRtmCertificateGenerator? soatRtmGenerator = null,
    GetSuggestedCommercialValueHandler? avaluoHandler = null,
    IFurTemplateResolver? templateResolver = null,
    IProcedureDeedResolver? deedResolver = null,
    IRepresentanteLegalDirectory? representanteDirectory = null,
    Certifications.ICertificationReader? certificationReader = null,
    IPersonalizedDocumentResolver? personalizedDocumentResolver = null,
    IMandateCustomTemplateBlobReader? mandateTemplateBlobReader = null,
    ITransitOfficeResolver? transitOfficeResolver = null,
    IIdentitySignatureCapture? identitySignatureCapture = null,
    IIdentitySignatureExtractor? identitySignatureExtractor = null,
    IMandateFormatTemplateProvider? mandateFormatTemplates = null,
    IIdentityLetterService? identityLetterService = null,
    ActorNameBreakdownReader? nameBreakdownReader = null)
    : IExpedienteHotDocumentsRegenerator, IMandatoRegenerador
{
    /// <summary>Bug #15224 — evento de bitácora: faltó un certificado de identidad al generar.</summary>
    public const string EventoCertificadoPendiente = "certificado_identidad_pendiente";

    // Bug #11613 — respaldo del gate de organismo: resuelve el OT habilitado por id para rellenar los
    // field_values `transit_office_*` cuando el trámite solo trae la COLUMNA transit_office_id. Default
    // inerte (NUNCA resuelve) en tests/DI que no lo ejercitan ⇒ el gate se comporta como antes.
    private readonly ITransitOfficeResolver _transitOfficeResolver =
        transitOfficeResolver ?? NullTransitOfficeResolver.Instance;

    // HU #11198 (AC3) — respaldo del directorio para el nombre del representante cuando el trámite no lo
    // trajo. Default inerte (nunca responde) en los tests que no lo ejercitan: sin él, el hueco queda
    // como estaba, que es el comportamiento previo.
    private readonly IRepresentanteLegalDirectory _representanteDirectory =
        representanteDirectory ?? NullRepresentanteLegalDirectory.Instance;

    // HU #11305 (Feature #11301, ADR-0041) — lector documental de certificaciones. Sustituye al
    // IRuesActorDataResolver, que consultaba el RUES EN VIVO al generar el PDF: una llamada saliente,
    // cobrada, en cada regeneración, que además dejaba el documento a merced de que el proveedor
    // estuviera arriba. Ahora todo sale de base de datos y generar el expediente cuesta cero llamadas
    // externas (D4). Default nulo en los tests que no lo ejercitan: se cae al respaldo sobre
    // field_values, que es el comportamiento previo menos la consulta.
    private readonly Certifications.ICertificationReader? _certificationReader = certificationReader;

    // ADR-0025 §4 / HU #10645 — baúl de firmas: cubre la identidad de un actor NIT y alimenta la
    // IMAGEN real de la firma en el FUR. Default seguro (NUNCA resuelve) en tests que no lo ejercitan.
    private readonly ISignatureVaultPolicy _vaultPolicy = vaultPolicy ?? NullSignatureVaultPolicy.Instance;

    // ADR-0036 (HU #10914) — Solicitud de trámite virtual (siempre). Opcional: los tests que no lo
    // ejercitan construyen el handler sin él (no se genera el documento).
    private readonly ISolicitudVirtualGenerator? _solicitudVirtualGenerator = solicitudVirtualGenerator;

    // ADR-0036 (HU #10915) — Contrato de mandato (condicional). Opcional: sin el generador no se emite.
    private readonly IMandatoGenerator? _mandatoGenerator = mandatoGenerator;

    // ADR-0036 (HU #10912/#10915) — config de mandato por OT (plantilla / exige a PN / mandatario
    // institucional). Default seguro (NUNCA resuelve ⇒ plantilla genérica, solo PJ) si no se inyecta.
    private readonly IMandateRequirementPolicy _mandatePolicy = mandatePolicy ?? NullMandateRequirementPolicy.Instance;

    // HU #13172 (Feature #13118) — plantilla publicada de cada formato de mandato. Opcional: sin él (tests y DI que no
    // lo ejercitan) el mandato se emite con la redacción del generador, como antes.
    private readonly IMandateFormatTemplateProvider? _mandateFormatTemplates = mandateFormatTemplates;

    // ADR-0036 §D9 (HU #10916) — directorio de mandatarios: rellena el firmante del PDF del mandato desde
    // instance.MandateSignerId (resuelto al aprobar). Default seguro (NUNCA resuelve) si no se inyecta.
    private readonly IMandateSignerDirectory _mandateDirectory = mandateDirectory ?? NullMandateSignerDirectory.Instance;

    private readonly IMandateCustomTemplateBlobReader _mandateTemplateBlob =
        mandateTemplateBlobReader ?? NullMandateCustomTemplateBlobReader.Instance;

    // HU #10920 (Feature #10918) — resuelve la plantilla de FUR según la clasificación del vehículo. Si no
    // se inyecta (tests), la plantilla es AUTOMOTOR (comportamiento previo intacto).
    private readonly IFurTemplateResolver? _templateResolver = templateResolver;

    // HU #10926 (ADR-0033) — resolutor de escrituras vigentes de las compañías (NIT) de los actores,
    // para adjuntarlas al consolidado. Default nulo (no resuelve) en tests que no lo ejercitan.
    private readonly IProcedureDeedResolver _deedResolver = deedResolver ?? NullProcedureDeedResolver.Instance;

    // HU #11316 (Feature #11309, ADR-0042) — ÚNICO puerto de sustitución por documento personalizado de
    // compañía. Default seguro (NUNCA sustituye) en tests/DI que no lo ejercitan, mismo patrón que el
    // resto de puertos opcionales del handler.
    private readonly IPersonalizedDocumentResolver _personalizedDocumentResolver =
        personalizedDocumentResolver ?? NullPersonalizedDocumentResolver.Instance;

    // HU #14547 — emisión del contrato de mandato, extraída para que la acción «Regenerar mandato y consolidado»
    // del SuperAdmin lo emita sin regenerar el FUR. Se arma con las mismas dependencias del handler.
    private MandatoEmisor? _mandatoEmisor;

    private MandatoEmisor MandatoEmisor => _mandatoEmisor ??= new MandatoEmisor(
        repo, certClient, storage, logger, _vaultPolicy, _mandatoGenerator, _mandatePolicy, _mandateDirectory,
        _mandateTemplateBlob, _mandateFormatTemplates, identitySignatureCapture, identitySignatureExtractor);

    /// <summary>
    /// HU #10860 (cascada β) — regenera el FUR y sus documentos en caliente (con fecha vigente) para
    /// que el consolidado del wizard los incluya frescos. Devuelve el código de error o null si fue ok.
    /// </summary>
    public async Task<string?> RegenerateHotDocumentsAsync(Guid id, Guid tenantId, CancellationToken ct = default)
    {
        var (_, error) = await HandleAsync(id, tenantId, ct);
        return error;
    }

    public async Task<(GenerarFurResult? Result, string? Error)> HandleAsync(
        Guid id,
        Guid tenantId,
        CancellationToken ct = default)
    {
        var (result, _, error) = await GenerarAsync(id, tenantId, soloMandato: false, userId: null, ct).ConfigureAwait(false);
        return (result, error);
    }

    /// <summary>
    /// HU #14547 (R1/R2) — vuelve a emitir SOLO el contrato de mandato, con el mandatario recalculado por la prelación
    /// de ADR-0066 contra la configuración vigente (<see cref="ModoFirmanteMandato.RecalcularSiempre"/>), sin regenerar
    /// el FUR ni el resto del expediente. Reutiliza el mismo armado de datos que el FUR (sellos, firmas, organismo).
    /// </summary>
    public async Task<(MandatoRegenerado? Result, string? Error)> RegenerarMandatoAsync(
        Guid id,
        Guid tenantId,
        Guid? userId,
        CancellationToken ct = default)
    {
        var (_, mandato, error) = await GenerarAsync(id, tenantId, soloMandato: true, userId, ct).ConfigureAwait(false);
        return (mandato, error);
    }

    private async Task<(GenerarFurResult? Result, MandatoRegenerado? Mandato, string? Error)> GenerarAsync(
        Guid id,
        Guid tenantId,
        bool soloMandato,
        Guid? userId,
        CancellationToken ct)
    {
        var instance = await repo.GetByIdWithFurGraphAsync(id, tenantId, ct);
        if (instance is null)
            return (null, null, "not_found");

        // Migración V1→V2 — el "modo foto" solo aplica a los migrados en estado FINAL. La generación
        // BORRA y re-inserta cada tipo (fur/compraventa/certificado), así que regenerar sobre un
        // aprobado o anulado destruiría los PDF históricos de V1 y los reemplazaría por mocks del
        // sistema.
        //
        // Un BORRADOR migrado sí debe poder generar: se trajo para seguir trabajándolo en V2, y sin FUR
        // no puede avanzar al consolidado ni radicarse. Ver el guard equivalente en ConsolidadoCommand,
        // que explica por qué no basta con el gate del gestor (HU #11051).
        if (instance.IsMigrated && TramiteEstado.EsFinal(instance.Status))
            return (null, null, "migrado_solo_lectura");

        // HU #14547 (R4) — la regeneración del mandato no toca la documentación definitiva de un estado final.
        if (soloMandato && TramiteEstado.EsFinal(instance.Status))
            return (null, null, RegenerarMandatoYConsolidadoHandler.EstadoNoPermite);

        // HU #14547 — el mandato personalizado de la compañía no nombra mandatario: se conserva (o se aplica) ANTES de
        // armar nada, sin capturar rúbricas ni tocar el firmante del trámite.
        // HU #15251 — el mandato que puso el Super Admin manda (también sobre el personalizado de la compañía): no se
        // emite otro a su lado ni se recalcula el firmante.
        if (soloMandato && instance.AdjuntosEfectivos().FirstOrDefault(a =>
                a.IsSuperAdminUpload && string.Equals(a.Tipo, "mandato", StringComparison.OrdinalIgnoreCase))
            is { } delSuperAdminVigente)
        {
            var firmante = instance.MandateSignerId;
            return (null, new MandatoRegenerado(delSuperAdminVigente.Id, firmante, firmante, SinFirmar: false,
                PersonalizadoConservado: false, SuperAdminConservado: true), null);
        }

        if (soloMandato && await TryMandatoPersonalizadoAsync(instance, tenantId, userId, ct).ConfigureAwait(false) is { } personal)
            return (null, personal.Mandato, personal.Error);

        var codigo = instance.TypeCode;
        // HU #10856 — matrícula inicial no tiene revisión técnico-mecánica: se oculta la tabla RTM.
        var esMatricula = string.Equals(codigo, TramiteTipologiaCatalog.CodigoMatriculaInicial, StringComparison.OrdinalIgnoreCase);

        // ADR-0051 — perfil de capacidades declaradas del tipo: sustituye la igualdad exacta con
        // TRASPASO_STANDARD (`esTraspaso`) en las seis dimensiones que antes se decidían por código
        // (§Contexto de la ADR). Se resuelve UNA sola vez aquí, no en cada punto de uso.
        var profile = ProcedureTypeGateProfile.FromJson(instance.ProcedureType?.GateProfile);
        var familyCode = instance.ProcedureType?.Family;

        // ADR-0051 Decisión 2 — roles que firman el FUR (comprador/vendedor/locatario), traducidos del
        // vocabulario de catálogo (OWNER/BUYER/LESSEE) con el MISMO helper que ya usa `biometricActors`
        // en otros consumidores (RuntConsultaExigida.ActorTypeDeEntidad). Sustituye los `esTraspaso ?
        // [comprador,vendedor] : [comprador]` de este archivo (sellos, exclusividad baúl/sello, firmas
        // del baúl, respaldo del directorio de RL y certificados de identidad — "mismo patrón que los
        // sellos").
        var signatureRoles = PartesDeclaradas.Firma(profile);

        // HU #10463 — la validación de identidad ya NO bloquea la GENERACIÓN del FUR/consolidado.
        // Gating PER-PERSONA (HU #10350): se referencia la identidad vigente de la persona (documento del
        // actor), no una fila propia del trámite. Si falta, el FUR se genera con el sello "NO FIRMADO" y sin
        // certificado (no se declara "APROBADO" en falso). La RADICACIÓN sí sigue exigiendo identidad (#10459).
        var identidadAprobada = await IdentityApprovalResolver.ResolveApprovedPartiesAsync(
            repo, instance, DateTimeOffset.UtcNow, ct, _vaultPolicy);
        // ADR-0051 Decisión 3 — BiometriaGateOk pasa a leer `biometricActors` del perfil (traducido con
        // el mismo helper), en vez de recalcular `esTraspaso`. Un perfil sin la llave (nunca ocurre en
        // el catálogo sembrado — ver ProcedureTypeValidator, que la exige cuando RequiresBiometrics es
        // true) cae al comportamiento previo: comprador+vendedor si el tipo exige vendedor, solo
        // comprador si no.
        var biometricRoles = PartesDeclaradas.Identidad(profile);
        var identidadValidada = BiometriaGateOk(identidadAprobada, biometricRoles);

        // Dedup defensivo: `field_values` NO tiene índice único sobre (procedure_instance_id,
        // field_key), así que un trámite con dos filas de la misma clave —escritas por dos caminos
        // concurrentes en el pasado— hacía que ToDictionary lanzara ArgumentException y dejaba el
        // trámite SIN poder generar documentos nunca más. Con el agrupado, gana la fila con valor no
        // vacío más reciente y la generación sigue.
        var fv = ProcedureFieldValues.ToDictionary(instance);
        // Misma idea que el organismo: si la placa vive en la columna denormalizada (o en `placa`)
        // y no en `plate`, los documentos la pintan. Si no hay ninguna, las casillas salen vacías
        // (matrícula antes de preasignar); no se escribe "___".
        ProcedureFieldValues.EnsurePlaca(fv, instance);

        // Gating organismo de tránsito: requiere transit_office_code no vacío en field_values.
        //
        // Bug #11613 — antes de rechazar, se rellena desde la COLUMNA instance.TransitOfficeId. Hay
        // trámites con organismo real y sin field_values del organismo: CreateProcedureInstanceCommand
        // escribe la columna a partir del request (es el camino de los borradores originados en ICT,
        // que resuelven el OT por nombre) y NO escribe ninguna clave `transit_office_*`; y
        // TramiteLifecycleService solo promueve field_values → columna al radicar, nunca al revés. En
        // matrícula inicial el SubmitGate tampoco exige organismo, así que ese trámite se radica, llega
        // a la bandeja del OT y al asignarle placa o aprobarlo la regeneración moría con
        // `organismo_requerido` pese a tener organismo.
        //
        // El relleno es SOLO EN MEMORIA (alimenta `fv`, el diccionario que arma los documentos) y NO
        // escribe `field_values`. La versión persistente reventaba en Postgres: el trigger
        // `tramites.trg_field_value_immutable` (BEFORE INSERT OR UPDATE OR DELETE) solo admite escrituras
        // en borrador, en rechazado con subsanación activa o sobre un puñado de claves del flujo de placa
        // — y este camino corre SIEMPRE sobre trámites ya radicados. El INSERT abortaba la transacción y
        // se perdía también el documento recién generado. Además, sin índice único sobre
        // (procedure_instance_id, field_key), dos generaciones concurrentes podían dejar dos filas de la
        // misma clave y romper para siempre el armado del diccionario. No persistir elimina las dos cosas.
        if (string.IsNullOrWhiteSpace(Get(fv, "transit_office_code"))
            && !await RellenarOrganismoEnMemoriaAsync(instance, tenantId, fv, ct))
        {
            return (null, null, "organismo_requerido");
        }

        // HU #11305 (Feature #11301, ADR-0041) — TODO lo certificado del expediente se resuelve aquí,
        // de una vez y CONTRA BASE DE DATOS. A partir de este punto generar el expediente no hace ni
        // una llamada saliente: la consulta en vivo al RUES que corría por cada regeneración —cobrada,
        // y capaz de dejar sin certificado un documento si el proveedor estaba caído— desaparece.
        var certs = _certificationReader is null
            ? Certifications.CertificationView.Empty
            : await _certificationReader.ForDocumentsAsync(instance.Id, tenantId, fv, ct);

        // HU #10488 — sello de identidad (texto) por parte para el espacio de firma del FUR. Solo cuando la
        // identidad está validada (si no, el mapper pinta "NO FIRMADO"). Se resuelve la validación aprobada+
        // vigente de cada parte (fila propia o identidad referenciada por documento, HU #10350).
        var sellosIdentidad = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (identidadValidada)
        {
            // ADR-0051 Decisión 2 — quién lleva sello de identidad en su espacio de firma lo dice
            // `signatureActors`, no `esTraspaso`.
            foreach (var slot in SignatureSlots(instance, signatureRoles))
            {
                var val = await ResolveApprovedValidationAsync(instance, slot.Actor, slot.Role, DateTimeOffset.UtcNow, ct);
                if (val is not null)
                {
                    // HU #14302 (AC3) — una identidad MANUAL sella con la serie y el hash de su carta; si la outbox aún no la
                    // generó (o se rindió) se genera aquí, ANTES de armar el sello y de tocar el expediente.
                    val = await EnsureCartaDeValidacionManualAsync(val, ct) ?? val;
                    sellosIdentidad[slot.Key] = BuildIdentidadSello(val);
                }
            }
        }

        // HU #10601, ampliado por HU #11257 (Feature #11254) y por ADR-0055 (HU #12129) — TODAS las
        // decisiones vigentes de la instancia (hasta dos desde HU #12128, una por AccionFamilia):
        // PrendaDecision.ToFurMarking(IEnumerable<string?>) resuelve YA en el dominio qué casillas
        // marca el FUR — Constitucion → 11, Levantamiento → 12, Ambos → 11 y 12 (antes de esta HU no
        // había productor de Ambos: la sobrecarga de una sola decisión no podía representarlo porque
        // el modelo solo admitía una fila vigente por instancia).
        // Defensivo: dobles de prueba sin configurar GetVigentesAsync no deben tumbar la generación
        // del FUR con NRE — se tratan como "sin prenda vigente" (comportamiento previo intacto).
        var prendasVigentes = await prendaRepo.GetVigentesAsync(id, tenantId, ct) ?? [];
        var prendaMarking = PrendaDecision.ToFurMarking(prendasVigentes.Select(p => p.Decision));
        var prendaConstitucion = prendasVigentes.FirstOrDefault(
            p => PrendaDecision.ToFurMarking(p.Decision) == FurPrendaMarking.Constitucion);
        var prendaLevantamiento = prendasVigentes.FirstOrDefault(
            p => PrendaDecision.ToFurMarking(p.Decision) == FurPrendaMarking.Levantamiento);

        // HU #10989, CF11 (HU #11257) — el documento del acreedor acompaña al nombre en el bloque de
        // observaciones, tanto en constitución como en levantamiento. Se lee solo cuando la marca no es
        // Ninguna: una fila previa 'registrar' que se reemplazó por 'levantar' no arrastra su acreedor
        // al FUR porque siempre se lee de las filas VIGENTES, nunca de historia.
        //
        // Caso histórico (0 o 1 vigente, Matrícula/Traspaso incluidos): compat total con el
        // comportamiento previo a ADR-0055 — un único hecho, así que "el" acreedor es el de esa única
        // fila (constitución si es esa la que hay, si no, levantamiento).
        var acreedorPrenda = prendaMarking != FurPrendaMarking.Ninguna
            ? (prendaConstitucion ?? prendaLevantamiento)?.AcreedorNombre
            : null;
        var acreedorPrendaDocumento = prendaMarking != FurPrendaMarking.Ninguna
            ? (prendaConstitucion ?? prendaLevantamiento)?.AcreedorDocumento
            : null;
        // Entidad ante la que se levantó el gravamen: la declara el párrafo 23 en el trámite de
        // levantamiento de prenda. Vacía en traspaso y matrícula, donde el literal no cambia. Se lee
        // SIEMPRE de la fila de levantamiento (nunca de la de constitución), también cuando Ambos.
        var entidadLevantamiento = prendaLevantamiento?.LevantamientoEntidad;
        // ADR-0055 — caso dual (Ambos): cada familia trae su PROPIO acreedor, sin mezclarlos con el de
        // la otra (Security: no filtrar el documento de un acreedor en el bloque de la otra familia).
        // Nulos fuera de Ambos: el bloque de observaciones usa acreedorPrenda/acreedorPrendaDocumento.
        var acreedorLevantamientoNombreDual = prendaMarking == FurPrendaMarking.Ambos
            ? prendaLevantamiento?.AcreedorNombre : null;
        var acreedorLevantamientoDocumentoDual = prendaMarking == FurPrendaMarking.Ambos
            ? prendaLevantamiento?.AcreedorDocumento : null;

        // HU #10645 (ADR-0025 §4) — imagen REAL de la firma del baúl por parte NIT cubierta: se descarga el
        // artefacto (best-effort) y se alimenta FurDocumentData.FirmaImagenes; el mapper la estampa en el
        // espacio de firma en vez del sello de texto. Si la descarga falla, NO rompe el FUR (cae al sello).
        var (firmaImagenes, firmaBaulMetadatos) = await ResolveVaultSignaturesAsync(instance, signatureRoles, ct);

        // Bug #11146 — UNA parte firma de UNA sola manera. Quien firma por el baúl no lleva sello de
        // validación de identidad en ningún documento, aunque su identidad esté vigente; quien firma con
        // la validación de identidad no lleva imagen del baúl. Los dos juntos dejaban el documento como
        // si la parte hubiera firmado dos veces por vías distintas.
        //
        // Va aquí, en el único punto donde se ensamblan los datos de TODOS los documentos, y no en cada
        // generador: la compraventa pintaba ambos y el mandato y la solicitud virtual resolvían la
        // exclusividad cada uno por su cuenta.
        //
        // Hay DOS motivos distintos para retirar el sello, y confundirlos borra firmas legítimas:
        //
        //  · <b>Elección explícita del baúl.</b> Se retira SIEMPRE, resuelva o no la imagen: si el baúl
        //    es el elegido y su descarga falla, la firma queda en blanco —visible— en vez de rellenarse
        //    a escondidas con un sello que el negocio no eligió.
        //
        //  · <b>Sin elección</b> (el caso normal): manda la precedencia del baúl (HU #11031), pero solo
        //    si REALMENTE hay firma. Sin ella se cae al sello de identidad, que es el comportamiento de
        //    siempre. Retirarlo aquí por el mero hecho de ser persona jurídica dejaba sin firma a
        //    comprador y vendedor con identidad validada y sin baúl.
        foreach (var slot in SignatureSlots(instance, signatureRoles))
        {
            var eligioBaul = FirmaBaulCobertura.EligioBaulExplicitamente(slot.Actor);
            var tieneFirmaDelBaul = firmaImagenes?.ContainsKey(slot.Key) == true;
            if (eligioBaul || tieneFirmaDelBaul)
                sellosIdentidad.Remove(slot.Key);
        }

        // La rúbrica hay que extraerla ANTES de GenerateFur: el certificado Kyverum se adjuntaba
        // después y esta generación salía siempre con sello de texto (el PNG quedaba para la siguiente).
        if (identidadValidada && identitySignatureCapture is not null)
        {
            foreach (var slot in SignatureSlots(instance, signatureRoles))
            {
                if (!sellosIdentidad.ContainsKey(slot.Key))
                    continue;
                await TryCaptureIdentitySignatureAsync(instance, slot.Role, slot.Actor, ct);
            }
        }

        var firmaIdentidadImagenes = await ResolveIdentitySignatureImagesAsync(instance, signatureRoles, sellosIdentidad, ct);

        // HU #10920 — plantilla + casilla numeral 4 según vehicle_class. Sin resolver → AUTOMOTOR, sin X.
        var classification = _templateResolver is not null
            ? await _templateResolver.ResolveMatchAsync(Get(fv, "vehicle_class"), ct)
            : new FurClassificationMatch(FurTemplateFormat.Automotor, null);

        // HU #11198 (AC3) — el nombre del representante lo manda el trámite; solo si no lo trajo se pide
        // al directorio de la compañía. Se resuelve ANTES de ensamblar para que AssembleData siga siendo
        // una función pura y síncrona.
        var nombresRlDirectorio = await ResolverNombresDelDirectorioAsync(instance, signatureRoles, ct);

        // Bug #15211 — apellidos estructurados de cada parte natural (se leen de base, sin llamar al RUNT).
        var desgloses = nameBreakdownReader is null
            ? null
            : await nameBreakdownReader.ReadAsync(instance, ct);

        var data = AssembleData(instance, codigo, profile, signatureRoles, fv, identidadValidada, sellosIdentidad, prendaMarking, acreedorPrenda, acreedorPrendaDocumento, entidadLevantamiento, acreedorLevantamientoNombreDual, acreedorLevantamientoDocumentoDual, firmaImagenes, firmaBaulMetadatos, classification.Format, nombresRlDirectorio, classification.FieldToFill, firmaIdentidadImagenes, desgloses);

        // HU #14547 — a partir de aquí solo el mandato: ni FUR, ni compraventa, ni solicitud, ni certificados.
        if (soloMandato)
        {
            var (mandato, errorMandato) = await RegenerarSoloMandatoAsync(instance, tenantId, userId, data, fv, ct).ConfigureAwait(false);
            return (null, mandato, errorMandato);
        }

        var now = DateTimeOffset.UtcNow;
        var docs = new List<FurDocumentDto>(3);

        // FUR siempre. Compraventa SIEMPRE en traspaso, aunque el usuario haya cargado la suya (ADR-0035,
        // que supersede la condición de ADR-0031): la del sistema lleva la declaración con el formato
        // oficial y los sellos de identidad. La del usuario NO se pierde ni se sobrescribe — el borrado
        // idempotente de abajo solo alcanza Source="system", así que ambas coexisten en el expediente.
        var generated = new List<GeneratedDocument> { generator.GenerateFur(data) };
        // ADR-0051 Decisión 4 — la compraventa del sistema se autogenera según lo que declare el tipo
        // (ADR-0035, matizada): `esTraspaso` exigía igualdad exacta con TRASPASO_STANDARD.
        // TRASPASO_UNILATERAL declara `generatesSaleDocument:false` explícito (no hay compraventa entre
        // dos partes: el locatario ya tenía el vehículo por contrato de leasing).
        if (profile.GeneratesSaleDocumentAllowed(familyCode))
            generated.Add(generator.GenerateCompraventa(data));

        // ADR-0036 (HU #10914) — Solicitud de trámite virtual: SIEMPRE (persona natural y jurídica).
        // Idempotente: el reemplazo por tipo (más abajo) sustituye el adjunto 'tramite_virtual' previo.
        if (_solicitudVirtualGenerator is not null)
            generated.Add(_solicitudVirtualGenerator.GenerateSolicitudVirtual(data));

        // ADR-0036 (HU #10915) — Contrato de mandato. El firmante se resuelve YA en borrador (HU-L8/L9):
        // default OT, default compañía o elección del wizard. Sin esos, el recuadro sale «Sin firmar».
        var mandatoEmitido = await MandatoEmisor.EmitirAsync(
            instance,
            data,
            Get(fv, TransitOfficeFieldKeys.Code),
            Get(fv, TransitOfficeFieldKeys.Name),
            Get(fv, TransitOfficeFieldKeys.CityName) ?? Get(fv, TransitOfficeFieldKeys.City),
            TransformacionesActivas(fv, data),
            ModoFirmanteMandato.ConservarGuardadoFueraDeBorrador,
            ct);
        if (mandatoEmitido is not null)
        {
            generated.Add(mandatoEmitido.Document);
        }
        else
        {
            // DT-3 (HU #11316) — guarda compartida: solo se retira el 'mandato' GENERADO POR EL
            // SISTEMA. Antes esta rama borraba por Tipo sin mirar el origen y destruía también el
            // documento personalizado de la compañía (Source='company', HU #11313) y su archivo. El
            // mandato personalizado sobrevive a esta limpieza; volver a aplicarse cuando el trámite
            // vuelva a exigir mandato es el bucle de persistencia de más abajo.
            AttachmentCleanup.RetirarGenerados(instance, repo, storage,
                a => string.Equals(a.Tipo, "mandato", StringComparison.OrdinalIgnoreCase));
        }

        // Bug #15224 (F-01/F-07) — certificados de identidad. Nunca se borra uno cargado por una persona (Source user/admin) ni
        // uno del sistema cuyo reemplazo no se obtuvo. Lo obtenido sustituye a su tipo en el bucle de persistencia.
        var sinCertificado = new List<string>();
        var sujetoPorTipo = new Dictionary<string, IdentitySubject?>(StringComparer.OrdinalIgnoreCase);
        var rolPorTipo = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var origenPorTipo = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        foreach (var role in signatureRoles)
        {
            // ADR-0053 — uno por actor; legacy sin actores cargados: uno por rol (ordinal 1).
            var actors = instance.Actors
                .Where(a => string.Equals(a.ActorType, role, StringComparison.OrdinalIgnoreCase))
                .OrderBy(a => a.Ordinal)
                .Cast<ProcedureInstanceActor?>()
                .DefaultIfEmpty(null)
                .ToList();

            foreach (var actor in actors)
            {
                var ordinal = actor is { Ordinal: > 0 } ? actor.Ordinal : 1;
                var tipo = IdentityCertificateAttachmentTipo.For(role, ordinal);
                sujetoPorTipo[tipo] = actor is null ? null : IdentitySubjectResolver.For(actor);
                rolPorTipo[tipo] = role;

                // Sin identidad completa no se emite ninguno (#10463 AC5).
                if (!identidadValidada)
                    continue;

                var (certificado, esperado, validacionId) = await TryDownloadIdentityCertificateAsync(
                    instance, role, ordinal, actor, ct);
                if (certificado is not null)
                {
                    generated.Add(certificado);
                    if (validacionId is { } origen)
                        origenPorTipo[certificado.Tipo] = origen;
                }
                else if (esperado)
                {
                    sinCertificado.Add(tipo);
                }
            }
        }

        var obtenidos = generated
            .Select(d => d.Tipo)
            .Where(IdentityCertificateAttachmentTipo.IsIdentityCertificate)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var conservados = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var prev in instance.Attachments
                     .Where(a => IdentityCertificateAttachmentTipo.IsIdentityCertificate(a.Tipo)
                                 && (string.Equals(a.Source, "system", StringComparison.OrdinalIgnoreCase)
                                     || string.Equals(a.Source, "company", StringComparison.OrdinalIgnoreCase)))
                     .ToList())
        {
            if (obtenidos.Contains(prev.Tipo))
                continue; // lo reemplaza el bucle de persistencia

            // Se conserva solo si sigue representando a alguien: el tipo aún existe, es de la persona actual y su parte sigue
            // acreditada (una identidad que dejó de acreditar retira su certificado, como antes).
            if (sujetoPorTipo.TryGetValue(prev.Tipo, out var sujeto)
                && identidadAprobada.Contains(rolPorTipo[prev.Tipo])
                && !await EsDeOtraPersonaAsync(instance, prev, rolPorTipo[prev.Tipo], sujeto, ct)
                && await EsAtribuibleAlSujetoAsync(instance, prev, rolPorTipo[prev.Tipo], sujeto, ct))
            {
                conservados.Add(prev.Tipo);
                continue;
            }

            storage.Delete(prev.StoragePath);
            instance.Attachments.Remove(prev);
            repo.RemoveAttachment(prev);
        }

        var certificadosPendientes = sinCertificado
            // HU #15251 — si el certificado lo puso el Super Admin, no falta nada.
            .Where(t => !instance.Attachments.TieneDocumentoDeSuperAdmin(t))
            .Select(t => new CertificadoPendiente(t, conservados.Contains(t)))
            .ToList();
        if (certificadosPendientes.Count > 0)
        {
            // Aviso visible y registrado: el expediente quedó sin el certificado nuevo (solo tipos, sin PII).
            var aviso = new ProcedureInstanceEvent
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                ProcedureInstanceId = id,
                Tipo = EventoCertificadoPendiente,
                Payload = JsonSerializer.Serialize(new
                {
                    certificados = certificadosPendientes.Select(c => new { tipo = c.Tipo, conserva_previo = c.ConservaPrevio }),
                }),
                CreatedAt = DateTimeOffset.UtcNow,
            };
            instance.Events.Add(aviso);
            repo.Add(aviso);
        }

        // HU #10589 — Certificado RUES por cada actor persona jurídica (NIT), Source=system, para que
        // se fusione en el consolidado. Independiente de la biométrica (una persona jurídica no valida
        // identidad biométrica).
        // HU #10990 — deja de emitirse UNO por trámite desde las rues_* de instancia: se resuelve POR
        // ACTOR (ver TryGenerateRuesCertificates). Los tipos que ya no aplican se retiran abajo.
        var certificadosRues = TryGenerateRuesCertificates(instance, certs);
        generated.AddRange(certificadosRues);

        var tiposRues = certificadosRues
            .Select(d => d.Tipo)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var prev in instance.Attachments
                     .Where(a => a.Tipo.StartsWith("certificado_rues", StringComparison.OrdinalIgnoreCase)
                                 && !a.IsSuperAdminUpload
                                 && !tiposRues.Contains(a.Tipo))
                     .ToList())
        {
            // Un actor que dejó de ser jurídico (o el trámite que se quedó sin PJ) no debe arrastrar su
            // certificado al consolidado. Los tipos que SÍ aplican los reemplaza el bucle de persistencia.
            storage.Delete(prev.StoragePath);
            instance.Attachments.Remove(prev);
            repo.RemoveAttachment(prev);
        }

        // HU #10762 — Certificado RNMC: si el preflight consultó el RNMC de alguna parte, emitir el
        // certificado (PDF, Source=system) con el resultado por parte para que se descargue del trámite y
        // se fusione en el consolidado. Best-effort: nunca bloquea el FUR.
        var (certificadoRnmc, aplicaRnmc) = TryGenerateRnmcCertificate(instance);
        if (certificadoRnmc is not null)
        {
            generated.Add(certificadoRnmc);
        }
        else if (!aplicaRnmc)
        {
            // Sin checks RNMC (o dejó de haberlos en una regeneración): retirar el certificado previo, para
            // que el consolidado no arrastre un resultado RNMC obsoleto. Solo cuando el RNMC NO aplica: si
            // aplicaba y la generación falló, se conserva el previo (borrarlo por un fallo transitorio
            // perdería un certificado válido).
            foreach (var prev in instance.Attachments
                         .Where(a => !a.IsSuperAdminUpload
                             && string.Equals(a.Tipo, "certificado_rnmc", StringComparison.OrdinalIgnoreCase))
                         .ToList())
            {
                storage.Delete(prev.StoragePath);
                instance.Attachments.Remove(prev);
                repo.RemoveAttachment(prev);
            }
        }

        // HU #10856 — "Certificado de vigencia SOAT Y RTM" (PDF con membrete FLIT) desde el RUNT
        // (field_values); en traspaso incluye además el bloque de Avalúo (Feature #10707). Best-effort,
        // Source=system (tipo certificado_soat_rtm). Valores ausentes en la consulta → EN BLANCO.
        if (soatRtmGenerator is not null)
        {
            // ADR-0051 Decisión 4 — el bloque de avalúo se imprime según `hasAppraisalBlock`, no según
            // `esTraspaso`. TRASPASO_UNILATERAL lo declara `false` explícito (no hay avalúo entre dos
            // partes: el locatario ya tenía el vehículo).
            AvaluoInfo? avaluo = profile.HasAppraisalBlockAllowed(familyCode)
                ? await BuildAvaluoAsync(instance.Id, tenantId, ct)
                : null;

            // D8 — se emite si hay AL MENOS UNA celda de SOAT o RTM con dato. El avalúo solo no basta:
            // ese bloque ya va en el FUR, y un certificado con las doce casillas en blanco no
            // certifica nada. Antes bastaba con tener una fecha de vencimiento.
            if (certs.HasSoatOrRtmData)
            {
                // HU #11136 — la RTM aplica solo en traspaso Y solo si el vehículo lleva matriculado
                // más que el periodo de gracia. Antes se pintaba en todo traspaso sin mirar antigüedad.
                // ADR-0051 — el negocio no distinguió avalúo y RTM en la especificación validada, así
                // que la RTM se conserva ACOPLADA a `hasAppraisalBlock` hasta que haya un requerimiento
                // que los separe (decisión documentada aquí, no en el ADR).
                var aplicaRtm = profile.HasAppraisalBlockAllowed(familyCode)
                    && Domain.Certifications.RtmSelection.Applies(certs.Vehicle, HoyEnColombia())
                    && certs.Rtm is not null;

                var soatRtmData = new SoatRtmCertificateData(
                    instance.Id,
                    instance.ReferenceNumber,
                    Get(fv, "plate"),
                    Get(fv, "runt_consulta_fecha"),
                    Bloque(certs.Soat, EstadoSoatDisplay(Get(fv, SoatGate.FieldKey))),
                    aplicaRtm ? Bloque(certs.Rtm, null) : null,
                    avaluo,
                    FuenteSoat: Fuente(certs.SoatFrom),
                    FuenteRtm: aplicaRtm ? Fuente(certs.RtmFrom) : null);
                generated.Add(soatRtmGenerator.GenerateSoatRtmCertificate(soatRtmData));
            }
            else
            {
                // HU #11307 — limpieza del huérfano. Este documento era el ÚNICO de los seis
                // generados que no la tenía: si una regeneración dejaba de cumplir la condición de
                // emisión (p. ej. el trámite cambió de tipología, o el dato de SOAT/RTM desapareció),
                // el certificado anterior se quedaba adjunto y el consolidado seguía arrastrando una
                // vigencia que ya nadie estaba afirmando.
                foreach (var prev in instance.Attachments
                             .Where(a => !a.IsSuperAdminUpload
                                 && string.Equals(a.Tipo, "certificado_soat_rtm", StringComparison.OrdinalIgnoreCase))
                             .ToList())
                {
                    storage.Delete(prev.StoragePath);
                    instance.Attachments.Remove(prev);
                    repo.RemoveAttachment(prev);
                }
            }
        }

        // HU #10926 — Escrituras: por cada actor persona jurídica (NIT) con una escritura activa y
        // vigente en el directorio del tenant (#10899), adjuntar su PDF (Source=system, tipo 'escritura'
        // para el vendedor/propietario y 'escritura_comprador' para el comprador) para que se fusione en
        // el consolidado.
        // HU #10936 — (1) selección: la más PRÓXIMA A VENCER por compañía (la decide el resolutor);
        // (2) persistencia: se guarda la referencia de la escritura usada (source_deed_id) en el
        // adjunto (deedIdPorTipo → bucle de persistencia); (3) CONGELADO tras entrega: una vez el
        // trámite fue ENTREGADO (o pasó a un estado posterior), NO se re-resuelve ni se reemplaza la
        // escritura — el adjunto vigente se conserva (no se trata como huérfano) para dejar fija la que
        // entró al registro. En estados previos a la entrega (borrador/preparado) se re-resuelve normal.
        // Si no hay escritura previa y el trámite ya está entregado, simplemente no se adjunta ninguna.
        // Congelado tras entrega: fuera de edición (borrador / rechazado+subsanación) y de
        // preparado no se re-resuelve la escritura — se conserva la que entró al registro.
        var tramiteYaEntregado =
            !TramiteEstado.PermiteEdicionDatos(instance.Status, instance.SubsanacionActiva)
            && !string.Equals(instance.Status, TramiteEstado.Preparado, StringComparison.OrdinalIgnoreCase);
        var deedIdPorTipo = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        if (!tramiteYaEntregado)
        {
            var escrituras = await _deedResolver.ResolveForActorsAsync(tenantId, instance.Actors, ct);
            var tiposEscritura = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var esc in escrituras)
            {
                generated.Add(new GeneratedDocument(esc.Tipo, esc.Filename, "application/pdf", esc.Content));
                tiposEscritura.Add(esc.Tipo);
                deedIdPorTipo[esc.Tipo] = esc.DeedId;
            }
            // Retirar escrituras previas cuyo tipo ya no aplica (regeneración): un actor que dejó de tener
            // escritura vigente no debe arrastrar la anterior al consolidado. Los tipos que SÍ aplican los
            // reemplaza idempotentemente el bucle de persistencia de abajo.
            foreach (var prev in instance.Attachments
                         .Where(a => (string.Equals(a.Tipo, "escritura", StringComparison.OrdinalIgnoreCase)
                                      || string.Equals(a.Tipo, "escritura_comprador", StringComparison.OrdinalIgnoreCase))
                                     && !a.IsSuperAdminUpload
                                     && !tiposEscritura.Contains(a.Tipo))
                         .ToList())
            {
                storage.Delete(prev.StoragePath);
                instance.Attachments.Remove(prev);
                repo.RemoveAttachment(prev);
            }
        }

        // HU #15251 — lo que puso el Super Admin no se vuelve a emitir: ni se pisa ni queda duplicado. Se informa en el
        // resultado para que quien pidió la generación siga viendo el documento vigente.
        foreach (var delSuperAdmin in instance.AdjuntosEfectivos()
                     .Where(a => a.IsSuperAdminUpload
                         && generated.Any(d => string.Equals(d.Tipo, a.Tipo, StringComparison.OrdinalIgnoreCase))))
        {
            docs.Add(new FurDocumentDto(delSuperAdmin.Id, delSuperAdmin.Tipo, delSuperAdmin.Filename, delSuperAdmin.Sha256));
        }
        var conservadosDelSuperAdmin = docs.Select(d => d.AttachmentId).ToHashSet();
        generated.RemoveAll(d => instance.Attachments.TieneDocumentoDeSuperAdmin(d.Tipo));

        // HU #11316 (Feature #11309, ADR-0042) — ÚNICO punto de sustitución por documento personalizado
        // de compañía (DT-1b). `generated` ya está COMPLETA: la aplicabilidad de cada documento la
        // decidió la lógica de arriba (si el mandato no aplica, ya salió por la rama `else` de arriba y
        // no hay nada que sustituir — restricción 6). Se resuelve una sola vez, contra los tipos
        // realmente presentes; en producción la lista de tipos habilitados está VACÍA hasta las HUs
        // #11317/#11318 (ver PersonalizedDocumentResolver), así que hoy esto nunca sustituye nada.
        var personalizedByTipo = new Dictionary<string, ResolvedPersonalizedDocument>(StringComparer.OrdinalIgnoreCase);
        var personalizedResolution = await _personalizedDocumentResolver.ResolveAsync(
            tenantId, generated.Select(d => d.Tipo), ct);
        foreach (var resolved in personalizedResolution.Resolved)
        {
            personalizedByTipo[resolved.Tipo] = resolved;
        }
        for (var i = 0; i < generated.Count; i++)
        {
            if (!personalizedByTipo.TryGetValue(generated[i].Tipo, out var resolved))
                continue;

            // Conserva el Tipo: el pie de página (DocumentLabels.Display), la matriz documental y el
            // orden del expediente se heredan gratis (DT-2/CF-03). El PDF entra COMPLETO al compositor
            // (DT-5) — sin inyectar ningún dato del trámite ni ninguna firma dentro del contenido.
            generated[i] = new GeneratedDocument(resolved.Tipo, resolved.Filename, "application/pdf", resolved.Content);
        }

        // DT-6 — aislamiento del fallo: el personalizado no se pudo leer/abrir. `generated` ya conserva
        // el documento del SISTEMA para ese tipo (nunca se tocó arriba); solo queda registrar el hecho,
        // sin datos personales.
        foreach (var unavailable in personalizedResolution.Unavailable)
        {
            var eventoNoDisponible = new ProcedureInstanceEvent
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                ProcedureInstanceId = id,
                Tipo = "documento_personalizado_no_disponible",
                Payload = JsonSerializer.Serialize(new
                {
                    tipo = unavailable.Tipo,
                    company_personalized_document_id = unavailable.PersonalizedDocumentId,
                    tenant_id = tenantId,
                    motivo = unavailable.Motivo,
                }),
                CreatedAt = now,
            };
            instance.Events.Add(eventoNoDisponible);
            repo.Add(eventoNoDisponible);
        }

        // (Re)generar el FUR SIEMPRE reemplaza el adjunto 'fur' (y, en traspaso, la compraventa) y puede
        // cambiar certificados/escrituras del expediente. Como el consolidado maestro (#10701) cachea su
        // copia con este flag (se pone true al generarlo en ConsolidadoMaestroCommand), hay que invalidarlo
        // en CUALQUIER regeneración para que su próxima vista lo refunda con el FUR/escrituras vigentes; si
        // no, seguiría sirviendo el consolidado con el FUR viejo (el del wizard ya regenera siempre; solo el
        // maestro cachea). R1 (ADR-0033) cubría solo el cambio de escrituras; aquí se generaliza al FUR.
        instance.ConsolidadoMaestroVigente = false;

        foreach (var doc in generated)
        {
            // Idempotencia: re-generar reemplaza el adjunto previo del mismo tipo GENERADO por el sistema
            // o SUSTITUIDO por la compañía (HU #11316 amplía a 'company': sin esto, una fila 'company'
            // previa sobreviviría junto a la nueva y quedarían DOS filas del mismo Tipo — la carrera de
            // DT-4/CF-09). Nunca se sobrescribe un documento cargado por el usuario (Source="user"), p.
            // ej. una compraventa autenticada (HU #10859, ADR-0031 — corrige el clobber).
            foreach (var prev in instance.Attachments.Where(a =>
                         string.Equals(a.Tipo, doc.Tipo, StringComparison.OrdinalIgnoreCase)
                         && (string.Equals(a.Source, "system", StringComparison.OrdinalIgnoreCase)
                             || string.Equals(a.Source, "company", StringComparison.OrdinalIgnoreCase))).ToList())
            {
                storage.Delete(prev.StoragePath);
                instance.Attachments.Remove(prev);
                repo.RemoveAttachment(prev);
            }

            var stored = await storage.SaveAsync(id, doc.Tipo, doc.Filename, new MemoryStream(doc.Content), ct);
            var esPersonalizado = personalizedByTipo.TryGetValue(doc.Tipo, out var personalizado);
            var attachment = new ProcedureInstanceAttachment
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                ProcedureInstanceId = id,
                Tipo = doc.Tipo,
                Filename = doc.Filename,
                Mimetype = doc.Mimetype,
                SizeBytes = stored.SizeBytes,
                Sha256 = stored.Sha256,
                StoragePath = stored.StoragePath,
                // DT-2 (HU #11316) — el adjunto sustituido por la compañía se distingue con Source
                // "company" (barato de leer en cada guarda futura); el resto conserva "system".
                Source = esPersonalizado ? "company" : "system",
                UploadedAt = now,
                // HU #10936 — traza la escritura usada en las escrituras de sistema; null en el resto.
                SourceDeedId = deedIdPorTipo.TryGetValue(doc.Tipo, out var deedId) ? deedId : null,
                // HU #11316 — traza la versión personalizada usada; null en cualquier otro adjunto.
                SourcePersonalizedDocumentId = esPersonalizado ? personalizado!.PersonalizedDocumentId : null,
                // Bug #15224 — de qué validación salió el certificado, para saber luego de quién es.
                SourceValidationId = origenPorTipo.TryGetValue(doc.Tipo, out var validacionOrigen) ? validacionOrigen : null,
            };
            // HU #13172 — el contrato de mandato del sistema registra con qué formato y versión de plantilla se emitió,
            // para que regenerarlo reproduzca esa versión y publicar una nueva no altere lo ya emitido.
            if (!esPersonalizado
                && mandatoEmitido is not null
                && string.Equals(doc.Tipo, "mandato", StringComparison.OrdinalIgnoreCase))
            {
                attachment.MandateFormatCode = mandatoEmitido.FormatCode;
                attachment.MandateFormatVersion = mandatoEmitido.FormatVersion;
            }

            instance.Attachments.Add(attachment);
            repo.Add(attachment);

            docs.Add(new FurDocumentDto(attachment.Id, doc.Tipo, doc.Filename, stored.Sha256));

            if (esPersonalizado)
            {
                var eventoEmitido = new ProcedureInstanceEvent
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId,
                    ProcedureInstanceId = id,
                    Tipo = "documento_personalizado_emitido",
                    Payload = JsonSerializer.Serialize(new
                    {
                        tipo = doc.Tipo,
                        company_personalized_document_id = personalizado!.PersonalizedDocumentId,
                        version = personalizado.Version,
                        sha256 = stored.Sha256,
                        paginas = personalizado.PageCount,
                    }),
                    CreatedAt = now,
                };
                instance.Events.Add(eventoEmitido);
                repo.Add(eventoEmitido);
            }
        }

        // Bitácora: evento append-only de generación del FUR.
        var evento = new ProcedureInstanceEvent
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ProcedureInstanceId = id,
            Tipo = "fur_generado",
            Payload = JsonSerializer.Serialize(new
            {
                documentos = docs
                    .Where(d => !conservadosDelSuperAdmin.Contains(d.AttachmentId))
                    .Select(d => new { d.Tipo, d.Filename, d.Sha256 }),
                generado_at = now,
            }),
            CreatedAt = now,
        };
        instance.Events.Add(evento);
        repo.Add(evento);

        // HU #10860 (ADR-0032) — el consolidado embebe el FUR y los certificados en caliente que se
        // acaban de (re)generar: el consolidado persistido queda stale, así que se invalida para que la
        // próxima petición lo regenere. Cierra la cascada en el sentido FUR→consolidado (el inverso lo
        // maneja ConsolidadoCommand). En la cascada consolidado→FUR es idempotente: ConsolidadoCommand
        // vuelve a subir el flag a true tras consolidar.
        instance.InvalidarConsolidados();

        await repo.SaveChangesAsync(ct);

        return (new GenerarFurResult(docs, certificadosPendientes.Count > 0 ? certificadosPendientes : null), null, null);
    }

    /// <summary>
    /// HU #14547 — emite el mandato del SISTEMA con <see cref="ModoFirmanteMandato.RecalcularSiempre"/> y lo sustituye con
    /// <see cref="ReemplazarMandatoAsync"/>. El evento <c>mandato_regenerado_admin</c> viaja en el mismo guardado.
    /// </summary>
    private async Task<(MandatoRegenerado? Mandato, string? Error)> RegenerarSoloMandatoAsync(
        ProcedureInstance instance,
        Guid tenantId,
        Guid? userId,
        FurDocumentData data,
        Dictionary<string, string?> fv,
        CancellationToken ct)
    {
        var anterior = instance.MandateSignerId;

        var emitido = await MandatoEmisor.EmitirAsync(
            instance,
            data,
            Get(fv, TransitOfficeFieldKeys.Code),
            Get(fv, TransitOfficeFieldKeys.Name),
            Get(fv, TransitOfficeFieldKeys.CityName) ?? Get(fv, TransitOfficeFieldKeys.City),
            TransformacionesActivas(fv, data),
            ModoFirmanteMandato.RecalcularSiempre,
            ct).ConfigureAwait(false);
        if (emitido is null)
        {
            instance.MandateSignerId = anterior;
            return (null, MandatoRegenerado.NoDisponible);
        }

        var nuevo = instance.MandateSignerId;
        var sinFirmar = emitido.RequiereFirmantePersona && emitido.Firmante is null;
        var (adjunto, error) = await ReemplazarMandatoAsync(
            instance, tenantId, userId, emitido.Document, "system", personalizadoId: null, emitido.FormatCode, emitido.FormatVersion,
            (_, att) => (RegenerarMandatoYConsolidadoHandler.EventoMandatoRegenerado, JsonSerializer.Serialize(new
            {
                // Solo ids: el nombre y el documento del mandatario viven en el directorio (sin PII de más).
                firmante_anterior_id = anterior,
                firmante_nuevo_id = nuevo,
                mandato_attachment_id = att.Id,
                sin_firmar = sinFirmar,
            })),
            anterior, ct).ConfigureAwait(false);

        return adjunto is null
            ? (null, error)
            : (new MandatoRegenerado(adjunto.Id, anterior, nuevo, sinFirmar, PersonalizadoConservado: false), null);
    }

    /// <summary>
    /// HU #14547 — el mandato personalizado de la compañía (HU #11313/#11316) manda y no nombra mandatario, así que ni
    /// se recalcula ni se sobrescribe <c>MandateSignerId</c>, ni se registra <c>mandato_regenerado_admin</c>:
    /// <list type="bullet">
    ///   <item>Ya hay uno (<c>Source='company'</c>): se conserva tal cual.</item>
    ///   <item>La compañía tiene uno vigente y el trámite aún no: se aplica (mismo punto de sustitución que el FUR) con el
    ///   evento <c>documento_personalizado_emitido</c>.</item>
    /// </list>
    /// <c>null</c> = no aplica; sigue la emisión del sistema.
    /// </summary>
    private async Task<(MandatoRegenerado? Mandato, string? Error)?> TryMandatoPersonalizadoAsync(
        ProcedureInstance instance, Guid tenantId, Guid? userId, CancellationToken ct)
    {
        var actual = instance.MandateSignerId;
        var conservado = instance.Attachments.FirstOrDefault(a =>
            string.Equals(a.Tipo, "mandato", StringComparison.OrdinalIgnoreCase)
            && string.Equals(a.Source, "company", StringComparison.OrdinalIgnoreCase));
        if (conservado is not null)
            return (new MandatoRegenerado(conservado.Id, actual, actual, SinFirmar: false, PersonalizadoConservado: true), null);

        if (!MandatoEmisor.Disponible)
            return null;

        var resolucion = await _personalizedDocumentResolver.ResolveAsync(tenantId, ["mandato"], ct).ConfigureAwait(false);
        var sustituto = resolucion.Resolved.FirstOrDefault(
            r => string.Equals(r.Tipo, "mandato", StringComparison.OrdinalIgnoreCase));
        if (sustituto is null)
            return null;

        var doc = new GeneratedDocument(sustituto.Tipo, sustituto.Filename, "application/pdf", sustituto.Content);
        var (adjunto, error) = await ReemplazarMandatoAsync(
            instance, tenantId, userId, doc, "company", sustituto.PersonalizedDocumentId, formatCode: null, formatVersion: null,
            (stored, _) => ("documento_personalizado_emitido", JsonSerializer.Serialize(new
            {
                tipo = doc.Tipo,
                company_personalized_document_id = sustituto.PersonalizedDocumentId,
                version = sustituto.Version,
                sha256 = stored.Sha256,
                paginas = sustituto.PageCount,
            })),
            actual, ct).ConfigureAwait(false);

        return adjunto is null
            ? (null, error)
            : (new MandatoRegenerado(adjunto.Id, actual, actual, SinFirmar: false, PersonalizadoConservado: false, PersonalizadoAplicado: true), null);
    }

    /// <summary>
    /// HU #14547 — sustituye SOLO el adjunto <c>mandato</c> del sistema con el reemplazo seguro de HU #12797 (sube, guarda
    /// y solo entonces borra el binario anterior); el cargado por el usuario no se toca. El evento de bitácora se agrega
    /// al grafo ANTES de <see cref="ConsolidadoReemplazoSeguro.ConfirmarAsync"/>, así que viaja en el mismo
    /// <c>SaveChanges</c> que el documento (atómico). Baja las dos marcas de vigencia: los consolidados embeben el mandato.
    /// Si algo falla, el firmante vuelve a <paramref name="firmanteAnterior"/>.
    /// </summary>
    private async Task<(ProcedureInstanceAttachment? Adjunto, string? Error)> ReemplazarMandatoAsync(
        ProcedureInstance instance,
        Guid tenantId,
        Guid? userId,
        GeneratedDocument doc,
        string source,
        Guid? personalizadoId,
        string? formatCode,
        int? formatVersion,
        Func<StoredFile, ProcedureInstanceAttachment, (string Tipo, string Payload)> evento,
        Guid? firmanteAnterior,
        CancellationToken ct)
    {
        StoredFile stored;
        try
        {
            stored = await storage.SaveAsync(instance.Id, doc.Tipo, doc.Filename, new MemoryStream(doc.Content), ct)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            GenerarFurLog.MandatoNoGuardado(logger, ex, instance.Id);
            instance.MandateSignerId = firmanteAnterior;
            return (null, "storage_unavailable");
        }

        var previos = ConsolidadoReemplazoSeguro.RetirarFilas(
            instance,
            repo,
            instance.Attachments
                .Where(a => string.Equals(a.Tipo, "mandato", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(a.Source, "system", StringComparison.OrdinalIgnoreCase))
                .ToList());
        var now = DateTimeOffset.UtcNow;
        var attachment = new ProcedureInstanceAttachment
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ProcedureInstanceId = instance.Id,
            Tipo = doc.Tipo,
            Filename = doc.Filename,
            Mimetype = doc.Mimetype,
            SizeBytes = stored.SizeBytes,
            Sha256 = stored.Sha256,
            StoragePath = stored.StoragePath,
            Source = source,
            UploadedAt = now,
            SourcePersonalizedDocumentId = personalizadoId,
            MandateFormatCode = formatCode,
            MandateFormatVersion = formatVersion,
        };
        instance.Attachments.Add(attachment);
        repo.Add(attachment);

        var (tipoEvento, payload) = evento(stored, attachment);
        var registro = new ProcedureInstanceEvent
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ProcedureInstanceId = instance.Id,
            Tipo = tipoEvento,
            Payload = payload,
            CreatedAt = now,
            CreatedBy = userId,
        };
        instance.Events.Add(registro);
        repo.Add(registro);

        var wizardAntes = instance.ConsolidadoWizardVigente;
        var maestroAntes = instance.ConsolidadoMaestroVigente;
        instance.InvalidarConsolidados();

        await ConsolidadoReemplazoSeguro.ConfirmarAsync(
            instance, repo, storage, stored, attachment, previos,
            () =>
            {
                instance.ConsolidadoWizardVigente = wizardAntes;
                instance.ConsolidadoMaestroVigente = maestroAntes;
                instance.MandateSignerId = firmanteAnterior;
                instance.Events.Remove(registro);
            },
            logger, ct).ConfigureAwait(false);

        return (attachment, null);
    }

    /// <summary>
    /// Gating biométrica PER-PERSONA (documento del actor): traspaso requiere comprador + vendedor con
    /// identidad vigente aprobada; matrícula requiere el comprador. Se referencia la validación vigente de
    /// la persona (HU #10350), no una fila propia del trámite; el set lo resuelve el handler con el repo.
    /// </summary>
    /// <summary>
    /// ADR-0051 Decisión 3 — comprueba TODOS los roles de <c>biometricActors</c> (ya traducidos a
    /// actor_type) en vez del ternario <c>esTraspaso</c>. Mismo resultado que antes para los tipos ya
    /// sembrados (comprador+vendedor en TRASPASO_STANDARD, solo comprador en matrícula);
    /// TRASPASO_UNILATERAL pasa a exigir solo vendedor.
    /// </summary>
    private static bool BiometriaGateOk(
        IReadOnlySet<string> identidadAprobadaPartes, string[] biometricRoles) =>
        biometricRoles.Length == 0 || biometricRoles.All(identidadAprobadaPartes.Contains);

    /// <summary>
    /// HU #11641 — ¿el trámite incluye esta transformación? La bandera <c>cambio_*</c> es la
    /// declaración explícita del gestor; el diff snapshot-RUNT vs efectivo la deduce cuando la
    /// bandera no viaja (trámites anteriores a que existiera). Cualquiera de las dos basta.
    /// </summary>
    private static bool Declarada(
        Dictionary<string, string?> fv, string bandera, string claveRunt, string claveEfectiva)
    {
        if (string.Equals(Get(fv, bandera)?.Trim(), "true", StringComparison.OrdinalIgnoreCase))
            return true;

        var runt = Get(fv, claveRunt);
        var efectivo = Get(fv, claveEfectiva);
        return !string.IsNullOrWhiteSpace(runt)
            && !string.IsNullOrWhiteSpace(efectivo)
            && !string.Equals(runt.Trim(), efectivo.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    private static FurDocumentData AssembleData(
        ProcedureInstance instance, string? codigo, ProcedureTypeGateProfile profile,
        string[] signatureRoles, Dictionary<string, string?> fv,
        bool identidadValidada, IReadOnlyDictionary<string, string> sellosIdentidad,
        FurPrendaMarking prendaMarking, string? acreedorPrenda, string? acreedorPrendaDocumento,
        string? entidadLevantamiento,
        string? acreedorLevantamientoNombreDual, string? acreedorLevantamientoDocumentoDual,
        IReadOnlyDictionary<string, byte[]>? firmaImagenes,
        IReadOnlyDictionary<string, FirmaBaulMetadata>? firmaBaulMetadatos,
        FurTemplateFormat templateFormat,
        IReadOnlyDictionary<string, string>? nombresRlDirectorio = null,
        string? fieldToFill = null,
        IReadOnlyDictionary<string, byte[]>? firmaIdentidadImagenes = null,
        IReadOnlyDictionary<ProcedureInstanceActor, DriverNames>? desgloses = null)
    {
        var partes = new List<DocumentParte>(3);
        AddParte(partes, instance, "comprador", nombresRlDirectorio, desgloses);
        // ADR-0051 Decisión 1 — RequiresSeller sigue significando exactamente lo mismo que hoy: hay
        // parte vendedora en el FUR. Solo deja de leerse a través de `esTraspaso` (igualdad exacta de
        // código con TRASPASO_STANDARD).
        if (profile.RequiresSeller)
            AddParte(partes, instance, "vendedor", nombresRlDirectorio, desgloses);
        if (instance.Actors.Any(x => string.Equals(x.ActorType, "locatario", StringComparison.OrdinalIgnoreCase)))
            AddParte(partes, instance, "locatario", nombresRlDirectorio, desgloses);

        var sellos = instance.Signatures
            .Where(s => s.Estado == SignatureEstados.Firmada)
            .Select(s => $"{s.Parte}/{s.DocTipo}: {s.Sha256 ?? "-"} ({s.FirmadoAt:O})")
            .ToList();

        var vehiculo = new VehiculoDatos(
            Marca: Get(fv, "vehicle_brand"),
            Linea: Get(fv, "vehicle_line"),
            Modelo: Get(fv, "vehicle_year"),
            // A4/B4 (HU #10673, ADR-0029) — los CAMPOS del vehículo del FUR (color/combustible) llevan el
            // dato ORIGINAL del RUNT (snapshot *_runt); la transformación declarada viaja solo en las
            // observaciones. Fallback al efectivo si no hay snapshot (trámites previos a la feature).
            Color: RuntOrEffective(fv, "vehicle_color_runt", "vehicle_color"),
            Clase: Get(fv, "vehicle_class"),
            Combustible: RuntOrEffective(fv, "vehicle_fuel_runt", "vehicle_fuel"),
            Cilindraje: Get(fv, "vehicle_engine_displacement"),
            Vin: Get(fv, "vin"),
            Placa: Get(fv, "plate"),
            // HU #10256 — datos ampliados desde RUNT/Verifik (field_values)
            NumeroMotor: Get(fv, "vehicle_engine_number"),
            NumeroChasis: Get(fv, "vehicle_chassis"),
            NumeroSerie: Get(fv, "vehicle_series"),
            // A4/B4 (HU #10673) — carrocería: igual que color/combustible, el campo del FUR lleva el dato
            // original del RUNT; la transformación declarada viaja solo en observaciones.
            TipoCarroceria: RuntOrEffective(fv, "vehicle_body_type_runt", "vehicle_body_type"),
            TipoServicio: Get(fv, "vehicle_service"),
            Capacidad: Get(fv, "vehicle_passengers"),
            PesoBruto: Get(fv, "vehicle_weight"),
            NumeroEjes: Get(fv, "vehicle_axles"),
            Alto: Get(fv, "vehicle_height"),
            Ancho: Get(fv, "vehicle_width"),
            Largo: Get(fv, "vehicle_length"),
            NumeroLlantas: Get(fv, "vehicle_tires"),
            TipoTraccion: Get(fv, "vehicle_traction"));

        // El encabezado del FUR lleva el organismo donde el vehículo está matriculado HOY. En casi
        // todos los tipos coincide con el canónico; en un radicado de cuenta no, porque ahí el
        // canónico es el DESTINO —quien aprueba— y el actual vive en las claves descriptivas. La
        // caída deja intactos los tipos que no las escriben.
        var organismoNombre = Get(fv, TransitOfficeFieldKeys.ActualName) ?? Get(fv, TransitOfficeFieldKeys.Name);
        var organismo = new OrganismoTransito(
            Codigo: Get(fv, TransitOfficeFieldKeys.ActualCode) ?? Get(fv, TransitOfficeFieldKeys.Code),
            Nombre: organismoNombre,
            Ciudad: TransitOfficeCity.ForDocuments(
                Get(fv, TransitOfficeFieldKeys.ActualCityName) ?? Get(fv, TransitOfficeFieldKeys.CityName)
                    ?? Get(fv, TransitOfficeFieldKeys.ActualCity) ?? Get(fv, TransitOfficeFieldKeys.City),
                organismoNombre));

        // ADR-0050 — en la familia OTROS solo entra la transformación que ES el trámite. Las banderas
        // y el diff RUNT↔efectivo son las dos vías por las que una transformación complementaria se
        // declaraba, y las dos quedan cerradas aquí: el PATCH ya no las acepta, pero un borrador
        // creado antes de esa guarda puede traerlas persistidas y el FUR no debe imprimirlas.
        var acumulaTransformaciones = profile.ComplementaryTransformationsAllowed(instance.ProcedureType?.Family);
        bool DeclaradaOBase(string bandera, string claveRunt, string claveEfectiva, TransformacionBase cual)
        {
            if (ProcedureTypeLayers.TransformacionDelTipo(codigo) == cual)
                return true;
            return acumulaTransformaciones && Declarada(fv, bandera, claveRunt, claveEfectiva);
        }

        // El blindaje no tiene par RUNT/efectivo que comparar —no es un atributo con «valor nuevo»,
        // es un hecho—, así que no pasa por DeclaradaOBase: su vía es la opción declarada, con la
        // bandera suelta como respaldo para los borradores abiertos antes de que la opción existiera.
        // Se descarta si el trámite no lo lleva, por la misma razón que las otras tres: un residuo
        // persistido no debe imprimirse.
        var blindajeOpcion = BlindajeOpciones.Parse(Get(fv, BlindajeOpciones.FieldKey));
        var blindajeDelTramite =
            ProcedureTypeLayers.TransformacionDelTipo(codigo) == TransformacionBase.Blindaje
            || (acumulaTransformaciones
                && string.Equals(Get(fv, MandatoObjetoComposer.Blindaje)?.Trim(), "true", StringComparison.OrdinalIgnoreCase));
        if (!blindajeDelTramite)
            blindajeOpcion = BlindajeOpcion.Ninguna;

        var transformaciones = new FurTransformacionesDeclaradas(
            Color: DeclaradaOBase(MandatoObjetoComposer.CambioColor, "vehicle_color_runt", "vehicle_color", TransformacionBase.Color),
            Carroceria: DeclaradaOBase(MandatoObjetoComposer.CambioCarroceria, "vehicle_body_type_runt", "vehicle_body_type", TransformacionBase.Carroceria),
            Combustible: DeclaradaOBase(MandatoObjetoComposer.CambioCombustible, "vehicle_fuel_runt", "vehicle_fuel", TransformacionBase.Combustible),
            // La casilla «vehículo blindado» declara el estado con el que QUEDA el vehículo, no el
            // trámite que se solicita: por eso el desmonte —que es un trámite de blindaje— la deja en
            // NO. Sin opción declarada se conserva el criterio previo: el tipo (o la bandera) basta
            // para el SI. Hasta aquí este campo nunca se poblaba, así que la casilla salía siempre en
            // NO incluso en un blindaje.
            Blindaje: blindajeDelTramite
                && (blindajeOpcion == BlindajeOpcion.Ninguna
                    || BlindajeOpciones.DejaElVehiculoBlindado(blindajeOpcion)));

        return new FurDocumentData(
            ProcedureInstanceId: instance.Id,
            ReferenceNumber: instance.ReferenceNumber,
            Modalidad: instance.FamilyCode,
            TipologiaCodigo: codigo,
            Vehiculo: vehiculo,
            Organismo: organismo,
            Partes: partes,
            ValorVenta: instance.Commercial?.ValorVenta,
            Causal: instance.Commercial?.Causal,
            SellosFirma: sellos,
            FechaTramite: ParseFechaTramite(Get(fv, "fur_processing_date")),
            Observaciones: ComposeObservacionesP23(
                codigo,
                partes,
                prendaMarking,
                acreedorPrenda,
                acreedorPrendaDocumento,
                entidadLevantamiento,
                acreedorLevantamientoNombreDual,
                acreedorLevantamientoDocumentoDual,
                fv,
                transformaciones,
                blindajeOpcion),
            FirmaImagenes: firmaImagenes,
            FirmaIdentidadImagenes: firmaIdentidadImagenes,
            FirmaBaulMetadatos: firmaBaulMetadatos,
            IdentidadValidada: identidadValidada,
            SellosIdentidad: sellosIdentidad,
            PrendaMarking: prendaMarking,
            AcreedorPrenda: acreedorPrenda,
            TemplateFormat: templateFormat,
            FieldToFill: fieldToFill,
            // Casilla 19 "EMPRESA VINCULADORA" del FUR: opcional, mismo canal field_values que el resto
            // del paso de vehículo/comercial. Get() ya devuelve null si la llave no existe.
            EmpresaVinculadoraRazonSocial: Get(fv, "empresa_vinculadora_razon_social"),
            EmpresaVinculadoraNit: Get(fv, "empresa_vinculadora_nit"),
            // HU #11641 — subtrámites simultáneos que marcan casilla propia. Se toma la bandera
            // DECLARADA por el gestor o, en su defecto, el diff RUNT vs efectivo: son dos formas de
            // enterarse de lo mismo y hasta ahora el FUR solo miraba la segunda, de modo que un
            // cambio declarado sobre un vehículo del que el RUNT no devolvió el dato original no se
            // marcaba en ninguna parte. Es el mismo criterio (`bandera || diff`) que ya usa el
            // wizard para pintar el subtrámite como activo, así que documento y pantalla dejan de
            // contradecirse.
            Transformaciones: transformaciones,
            // ADR-0050 — identidad del tipo (qué ES) y su capacidad (qué EXIGE). La segunda decide
            // si el FUR estampa sección de comprador, que no es deducible del nombre ni del código.
            ProcedureTypeCode: instance.ProcedureType?.Code,
            ProcedureTypeName: instance.ProcedureType?.Name,
            ProcedureFamily: instance.ProcedureType?.Family,
            RequiereVendedor: profile.RequiresSeller,
            // ADR-0051 — roles que firman el FUR, ya traducidos a actor_type. FurFieldMapper los usa
            // para condicionar el bloque de firma del comprador a que el tipo realmente lo exija (antes
            // llamaba a IdentidadOrSello incondicionalmente).
            SignatureActors: signatureRoles)
        {
            // HU #11030 — tenant contra el que se resuelve el baúl del mandatario.
            TenantIdParaFirmas = instance.TenantId,
        };
    }

    /// <summary>
    /// Párrafo 23: concatena tipo (leasing/unilateral) + prenda + transformaciones + blindaje +
    /// vinculadora + texto libre.
    /// </summary>
    private static string? ComposeObservacionesP23(
        string? codigo,
        IReadOnlyList<DocumentParte> partes,
        FurPrendaMarking prendaMarking,
        string? acreedorPrenda,
        string? acreedorPrendaDocumento,
        string? entidadLevantamiento,
        string? acreedorLevantamientoNombreDual,
        string? acreedorLevantamientoDocumentoDual,
        Dictionary<string, string?> fv,
        FurTransformacionesDeclaradas transformaciones,
        BlindajeOpcion blindajeOpcion)
    {
        // ADR-0055 — con Ambos, cada familia trae su PROPIO acreedor (ComposeDual); en los demás
        // casos (0 o 1 vigente, comportamiento histórico) sigue siendo el Compose de 4 parámetros.
        var bloquePrenda = prendaMarking == FurPrendaMarking.Ambos
            ? FurPrendaObservation.ComposeDual(
                acreedorPrenda, acreedorPrendaDocumento,
                acreedorLevantamientoNombreDual, acreedorLevantamientoDocumentoDual,
                entidadLevantamiento)
            : FurPrendaObservation.Compose(prendaMarking, acreedorPrenda, acreedorPrendaDocumento, entidadLevantamiento);

        // Orden canónico (REGLAS-NUMERAL-3): tipo → copropiedad → PPT → gravamen → transformaciones → …
        var automatico = FurPrendaObservation.Join(
            FurTramiteObservation.Compose(
                codigo,
                partes,
                new FurTramiteObservationContext(
                    CancelacionCausal: Get(fv, CancelacionCausales.FieldKey),
                    OrganismoDestino: Get(fv, TransitOfficeFieldKeys.DestinoName)
                                      ?? Get(fv, TransitOfficeFieldKeys.Name),
                    Placa: Get(fv, "plate"))),
            FurPrendaObservation.Join(
                FurCopropiedadObservation.Compose(partes),
                FurPrendaObservation.Join(
                FurPptObservation.Compose(partes),
                FurPrendaObservation.Join(
                bloquePrenda,
                FurPrendaObservation.Join(
                    FurTransformationObservations.ComposeDeclaradas(
                        transformaciones,
                        // Solo el valor NUEVO: vacío o igual al del RUNT no se declara (ver ValorNuevo).
                        FurTransformationObservations.ValorNuevo(
                            Get(fv, "vehicle_color_runt"), Get(fv, "vehicle_color"),
                            transformaciones.Color),
                        FurTransformationObservations.ValorNuevo(
                            Get(fv, "vehicle_fuel_runt"), Get(fv, "vehicle_fuel"),
                            transformaciones.Combustible),
                        FurTransformationObservations.ValorNuevo(
                            Get(fv, "vehicle_body_type_runt"), Get(fv, "vehicle_body_type"),
                            transformaciones.Carroceria)),
                    FurPrendaObservation.Join(
                        FurBlindajeObservation.Compose(blindajeOpcion),
                        FurServicioVinculadoraObservation.Compose(
                            Get(fv, "vehicle_service"),
                            Get(fv, "empresa_vinculadora_razon_social"),
                            Get(fv, "empresa_vinculadora_nit"))))))));

        return FurObservacionesComposer.Componer(automatico, Get(fv, "fur_observations"));
    }

    /// <summary>
    /// HU #10645 (ADR-0025 §4) — resuelve la IMAGEN de la firma del baúl por parte con actor JURÍDICO (NIT)
    /// cubierto por una firma activa+vigente. Descarga el artefacto vía <see cref="IAttachmentStorage.OpenReadAsync"/>
    /// (best-effort) y lo mapea por rol ("comprador"/"vendedor") para <see cref="FurDocumentData.FirmaImagenes"/>;
    /// los metadatos del baúl (<see cref="FurDocumentData.FirmaBaulMetadatos"/>) se estampan a la derecha de la
    /// imagen. NUNCA rompe el FUR: cualquier fallo de lectura se registra como warning y la parte cae al sello
    /// de texto. Devuelve null en ambos diccionarios si ninguna parte tiene firma de baúl.
    /// </summary>
    private async Task<(IReadOnlyDictionary<string, byte[]>? Images, IReadOnlyDictionary<string, FirmaBaulMetadata>? Metadata)> ResolveVaultSignaturesAsync(
        ProcedureInstance instance, string[] roles, CancellationToken ct)
    {
        Dictionary<string, byte[]>? images = null;
        Dictionary<string, FirmaBaulMetadata>? metadata = null;

        // Trámite radicado ⇒ la firma sale de la COPIA tomada al radicar (imagen propia del trámite), nunca del
        // baúl en vivo: así una regeneración posterior (aprobación del OT, asignación de placa) conserva la firma
        // aunque el baúl haya vencido. Borrador ⇒ baúl en vivo.
        var vault = await FirmaBaulCopias.EfectivaAsync(repo, _vaultPolicy, instance, ct);

        foreach (var slot in SignatureSlots(instance, roles))
        {
            if (slot.Actor is null || !FirmaBaulCobertura.Aplica(slot.Actor))
                continue;

            var subject = IdentitySubjectResolver.For(slot.Actor);
            if (string.IsNullOrWhiteSpace(subject.TipoDocumento) || string.IsNullOrWhiteSpace(subject.NumeroDocumento))
                continue;

            var match = await vault.ResolveAsync(
                instance.TenantId, subject.TipoDocumento.Trim(), subject.NumeroDocumento.Trim(), ct);
            if (match is null || string.IsNullOrWhiteSpace(match.StoragePath))
                continue;

            try
            {
                var stream = await storage.OpenReadAsync(match.StoragePath, ct);
                if (stream is null)
                    continue;

                await using (stream.ConfigureAwait(false))
                {
                    using var ms = new MemoryStream();
                    await stream.CopyToAsync(ms, ct);
                    if (ms.Length == 0)
                        continue;
                    (images ??= new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase))[slot.Key] = ms.ToArray();
                    (metadata ??= new Dictionary<string, FirmaBaulMetadata>(StringComparer.OrdinalIgnoreCase))[slot.Key] =
                        new FirmaBaulMetadata(
                            match.DocumentNumber,
                            match.FullName,
                            match.VigenciaDesde,
                            match.VigenciaHasta,
                            match.SignatureVaultId,
                            match.CodigoHash);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Best-effort (ADR-0025 §4): si el artefacto de firma no se puede leer, se omite la imagen y la
                // parte cae al sello de texto. No se bloquea la generación del FUR.
                GenerarFurLog.FirmaBaulNoDisponible(logger, ex, instance.Id);
            }
        }

        return (images, metadata);
    }

    /// <summary>
    /// PNG de la rúbrica Kyverum por parte que aún firma por identidad (sello no retirado por el baúl).
    /// Best-effort: si el path no se puede leer, esa parte queda con sello de texto.
    /// </summary>
    private async Task<IReadOnlyDictionary<string, byte[]>?> ResolveIdentitySignatureImagesAsync(
        ProcedureInstance instance,
        string[] roles,
        Dictionary<string, string> sellosIdentidad,
        CancellationToken ct)
    {
        Dictionary<string, byte[]>? images = null;
        foreach (var slot in SignatureSlots(instance, roles))
        {
            if (!sellosIdentidad.ContainsKey(slot.Key))
                continue;

            var val = await ResolveApprovedValidationAsync(instance, slot.Actor, slot.Role, DateTimeOffset.UtcNow, ct);
            if (val is null || string.IsNullOrWhiteSpace(val.SignatureImagePath))
                continue;

            try
            {
                var stream = await storage.OpenReadAsync(val.SignatureImagePath, ct);
                if (stream is null)
                    continue;
                await using (stream.ConfigureAwait(false))
                {
                    using var ms = new MemoryStream();
                    await stream.CopyToAsync(ms, ct);
                    if (ms.Length == 0)
                        continue;
                    var bytes = ms.ToArray();
                    // Bug #14661 — la firma de una validación MANUAL es un PNG opaco de fondo blanco: no pasa el
                    // filtro de transparencia de Kyverum (IsUsableInk) y se descartaba en silencio. Con extractor
                    // solo se exige tinta visible y se le quita el fondo; el tope es el de la captura manual.
                    if (identitySignatureExtractor is not null
                        && string.Equals(val.Provider, BiometricProviders.Manual, StringComparison.OrdinalIgnoreCase))
                    {
                        if (bytes.Length > ManualCapture.ManualCaptureImages.MaxSignatureBytes)
                            continue;
                        var lista = identitySignatureExtractor.PrepareManualSignature(bytes);
                        if (lista is null)
                            continue;
                        bytes = lista;
                    }
                    else
                    {
                        // Bug #13304 — paridad con la impronta: por encima del tope del extractor no se
                        // decodifica ni se estampa, haya o no extractor; queda el sello de texto.
                        if (bytes.Length > IdentitySignatureImageFormat.MaxArtifactBytes)
                            continue;
                        if (!IdentitySignatureImageFormat.IsSupported(bytes))
                            continue;
                        if (identitySignatureExtractor is not null && !identitySignatureExtractor.IsUsableInk(bytes))
                            continue;
                    }
                    (images ??= new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase))[slot.Key] = bytes;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                GenerarFurLog.FirmaBaulNoDisponible(logger, ex, instance.Id);
            }
        }

        return images;
    }

    /// <summary>¿El actor es persona JURÍDICA (NIT/N)? Solo estos consumen el baúl de firmas (ADR-0025 §4).</summary>
    // Bug #11141 — delega en el predicado compartido para que no queden dos definiciones de
    // "persona jurídica" que puedan separarse con el tiempo.
    private static bool EsActorJuridico(string? documentType) =>
        FirmaBaulCobertura.EsJuridico(documentType);

    /// <summary>
    /// Resuelve la validación biométrica APROBADA+VIGENTE de una parte para el sello del FUR: primero la fila
    /// propia del trámite; si no, la identidad vigente REFERENCIADA por documento del actor (HU #10350, sin
    /// clonar). Devuelve null si la parte no tiene identidad aprobada vigente.
    /// </summary>
    private async Task<ProcedureInstanceBiometricValidation?> ResolveApprovedValidationAsync(
        ProcedureInstance instance, ProcedureInstanceActor? actor, string role, DateTimeOffset now, CancellationToken ct)
    {
        var subject = actor is null ? null : IdentitySubjectResolver.For(actor);

        // Salida de borrador: una identidad ya vencida solo vale si el tramite salio ANTES del vencimiento.
        var hitos = IdentityApprovalResolver.TieneVencidaLocal(instance, now)
            ? await IdentityApprovalResolver.HitosAsync(repo, instance, ct)
            : default;

        // Fila propia aprobada+vigente del rol Y del documento del sujeto actual. El filtro por documento es
        // PARIDAD EXACTA con el gate (IdentityApprovalResolver.HasLocalVigente): sin él, una fila propia con
        // documento desfasado (documento editado tras validar) haría que el gate aprobara por la identidad
        // referenciada mientras el sello estamparía otro documento/certificado — inconsistencia en el FUR.
        var own = instance.BiometricValidations
            .Where(v =>
                string.Equals(v.PartyRole, role, StringComparison.OrdinalIgnoreCase)
                && BiometricRules.EsAprobadaVigenteParaTramite(v, instance.Status, now, hitos.Salida, hitos.Aprobacion)
                && BiometricRules.DocumentoCoincide(v, subject?.TipoDocumento, subject?.NumeroDocumento))
            .OrderByDescending(v => hitos.Aprobacion is { } aprobado && v.ValidatedAt <= aprobado)
            .ThenByDescending(v => v.ValidatedAt)
            .FirstOrDefault();
        if (own is not null)
            return own;

        // Identidad vigente REFERENCIADA por documento del sujeto (HU #10350, sin clonar).
        if (subject is not null && !string.IsNullOrWhiteSpace(subject.TipoDocumento) && !string.IsNullOrWhiteSpace(subject.NumeroDocumento))
        {
            return await IdentityApprovalResolver.ReferenciadaParaTramiteAsync(
                repo, instance, subject.TipoDocumento.Trim(), subject.NumeroDocumento.Trim(), now, ct);
        }

        return null;
    }

    /// <summary>
    /// Sello de texto de la validación biométrica (HU #10488): documento, uuid de la validación, serie/hash del
    /// certificado (firmaSerie) y fechas de aprobación/vencimiento (día calendario Colombia). Multilínea: el
    /// overlay del FUR lo pinta línea a línea en el espacio de firma.
    /// </summary>
    private static string BuildIdentidadSello(ProcedureInstanceBiometricValidation v) =>
        IdentidadSelloText.Build(v);

    /// <summary>
    /// ADR-0036 (HU #10915) — Genera el Contrato de Mandato siempre que haya generador y código de OT
    /// (persona natural y jurídica). Resuelve la config del OT por el <c>transit_office_code</c>;
    /// sin generador o sin código de OT devuelve <c>null</c> (el caller retira el mandato previo).
    /// El firmante (mandatario) va <c>null</c> en preparado: HU #10916 lo resuelve al aprobar y regenera.
    /// </summary>
    /// <summary>
    /// HU #11206 — transformaciones declaradas en el trámite (<c>field_values</c> con valor <c>true</c>).
    /// Se leen aquí y no en el generador para que el documento no dependa del formato de almacenamiento.
    /// </summary>
    private static IReadOnlyList<string> TransformacionesActivas(
        Dictionary<string, string?> fv,
        FurDocumentData data)
    {
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // ADR-0050 — las banderas sueltas de field_values son la vía de los trámites simultáneos, y
        // la familia OTROS no los tiene. Ahí el objeto del mandato lo compone SOLO la capa del tipo
        // base (las tres líneas de `data.Transformaciones` de abajo, ya filtradas en AssembleData, y
        // el blindaje por código): un mandato que autorice un cambio de color «además» del blindaje
        // faculta al mandatario para un trámite que el poderdante no encargó.
        if (ProcedureTypeLayers.FamiliaAcumulaComplementarios(data.ProcedureFamily))
        {
            foreach (var clave in new[]
                     {
                         MandatoObjetoComposer.CambioColor,
                         MandatoObjetoComposer.CambioCarroceria,
                         MandatoObjetoComposer.CambioCombustible,
                         MandatoObjetoComposer.Blindaje,
                     })
            {
                if (string.Equals(Get(fv, clave)?.Trim(), "true", StringComparison.OrdinalIgnoreCase))
                    keys.Add(clave);
            }
        }

        if (data.Transformaciones.Color)
            keys.Add(MandatoObjetoComposer.CambioColor);
        if (data.Transformaciones.Carroceria)
            keys.Add(MandatoObjetoComposer.CambioCarroceria);
        if (data.Transformaciones.Combustible)
            keys.Add(MandatoObjetoComposer.CambioCombustible);
        if (data.Transformaciones.Blindaje)
            keys.Add(MandatoObjetoComposer.Blindaje);

        var code = data.ProcedureTypeCode ?? data.TipologiaCodigo;
        if (!string.IsNullOrWhiteSpace(code)
            && code.Contains("BLINDAJE", StringComparison.OrdinalIgnoreCase))
        {
            keys.Add(MandatoObjetoComposer.Blindaje);
        }

        return [.. keys];
    }

    /// <summary>
    /// HU #10589 / HU #10990 — Genera UN certificado RUES por cada actor persona jurídica del trámite.
    ///
    /// <para><b>HU #11305 (Feature #11301, ADR-0041) — se retira la consulta en vivo (D4).</b> Todo sale
    /// del lector documental: tabla canónica → respaldo sobre <c>field_values</c> (snapshot congelado y,
    /// si no, las <c>rues_*</c> de instancia, que son de instancia y solo sirven a UNA compañía) → nada.
    /// Sin dato persistido <b>no se emite el certificado</b>, y esa es la contrapartida que el PO aceptó
    /// a sabiendas: las compañías precargadas del directorio de representantes legales dejan de tener
    /// este anexo, que hoy consiguen por una llamada saliente en cada regeneración.</para>
    ///
    /// <para><b>No se emite un certificado sin datos de registro.</b> Antes se emitía siempre que
    /// hubiera un actor NIT, aunque saliera con la razón social y 19 casillas en blanco. Un
    /// certificado en blanco no certifica nada.</para>
    ///
    /// <para><b>Tipos:</b> el comprador conserva <c>certificado_rues</c> (retrocompatible) y el resto
    /// de roles llevan sufijo (<c>certificado_rues_vendedor</c>), mismo patrón que
    /// <c>certificado_identidad</c>, de modo que ambos coexistan en el expediente.</para>
    /// </summary>
    /// <summary>Día calendario colombiano. No se usa UTC: un certificado imprime un día civil.</summary>
    private static DateOnly HoyEnColombia() =>
        DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(ColombiaTime.Offset).DateTime);

    /// <summary>
    /// Traduce una certificación canónica al bloque del documento. Solo formato: el parsing ya ocurrió
    /// una vez, al persistir. Valor ausente ⇒ celda en blanco (regla HU #10856).
    /// </summary>
    private static SoatRtmBlock Bloque(
        Domain.Certifications.SoatCertification? soat, string? estadoOverride) =>
        soat is null
            ? new SoatRtmBlock()
            : new SoatRtmBlock(
                Poliza: soat.PolicyNumber.ToDocumentText(),
                FechaVigencia: soat.ValidFrom.ToDocumentText(),
                FechaVencimiento: soat.ValidUntil.ToDocumentText(),
                FechaExpedicion: soat.IssuedOn.ToDocumentText(),
                Entidad: soat.Insurer.ToDocumentText(),
                // El estado del SOAT lo sigue mandando la llave del gate: es la que ve el OT y la que
                // el frontend compara estricto. No se deriva aquí para no abrir dos verdades.
                Estado: estadoOverride ?? soat.Status.ToDocumentText());

    private static SoatRtmBlock Bloque(
        Domain.Certifications.RtmCertification? rtm, string? estadoOverride) =>
        rtm is null
            ? new SoatRtmBlock()
            : new SoatRtmBlock(
                Poliza: rtm.CertificateNumber.ToDocumentText(),
                FechaVigencia: rtm.ValidFrom.ToDocumentText(),
                FechaVencimiento: rtm.ValidUntil.ToDocumentText(),
                FechaExpedicion: rtm.IssuedOn.ToDocumentText(),
                Entidad: rtm.Cda.ToDocumentText(),
                Estado: estadoOverride ?? rtm.Status.ToDocumentText());

    /// <summary>
    /// Pie de procedencia del bloque. El texto fijo del certificado afirma una consulta al RUNT que
    /// puede no haber ocurrido: hay celdas que salen del OCR de un PDF cargado por el operador.
    /// </summary>
    private static string? Fuente(Domain.Certifications.CertificationProvenance? provenance)
    {
        if (provenance is null || provenance.ObservedAt == DateTimeOffset.MinValue)
            return null;

        var etiqueta = provenance.Source switch
        {
            Domain.Certifications.CertificationSourceKind.Consultation => "RUNT 2.0",
            Domain.Certifications.CertificationSourceKind.Ocr => "documento cargado",
            Domain.Certifications.CertificationSourceKind.User => "registro manual",
            _ => "registro del trámite",
        };

        return provenance.ToDocumentFooter(etiqueta);
    }

    private List<GeneratedDocument> TryGenerateRuesCertificates(
        ProcedureInstance instance, Certifications.CertificationView certs)
    {
        var docs = new List<GeneratedDocument>(2);

        foreach (var actor in instance.Actors.Where(a => EsActorJuridico(a.DocumentType)))
        {
            var nit = actor.DocumentNumber?.Trim();
            if (string.IsNullOrEmpty(nit))
                continue;

            // El lector ya resolvió tabla → respaldo. Aquí no hay ninguna llamada saliente.
            var merchant = certs.Merchant(nit);
            if (merchant is null || !merchant.CanBeCertified)
            {
                GenerarFurLog.CertificadoRuesSinDatos(logger, instance.Id);
                continue;
            }

            var datos = merchant.Fields;
            var razonSocial = Val(datos, "rues_razon_social")!;   // CanBeCertified ya lo garantizó.

            var data = new RuesCertificateData(
                instance.Id,
                instance.ReferenceNumber,
                RazonSocial: razonSocial,
                Nit: Val(datos, "rues_nit") ?? nit,
                Estado: Val(datos, "rues_estado") ?? string.Empty,
                MatriculaMercantil: Val(datos, "rues_matricula_mercantil"),
                CamaraComercio: Val(datos, "rues_camara_comercio"),
                Sigla: Val(datos, "rues_sigla"),
                FechaMatricula: Val(datos, "rues_fecha_matricula"),
                UltimoAnoRenovado: Val(datos, "rues_ultimo_ano_renovado"),
                FechaRenovacion: Val(datos, "rues_fecha_renovacion"),
                Direccion: Val(datos, "rues_direccion"),
                Municipio: Val(datos, "rues_municipio"),
                Categoria: Val(datos, "rues_categoria"),
                ActividadEconomica: Val(datos, "rues_actividad_economica"),
                TipoOrganizacion: Val(datos, "rues_tipo_organizacion"),
                // HU #10589 (Feature #10852) — resto del REGISTRO COMERCIAL + representación legal + actividades.
                TipoCompania: Val(datos, "rues_tipo_compania"),
                Email: Val(datos, "rues_email"),
                IdRm: Val(datos, "rues_id_rm"),
                FechaActualizacion: Val(datos, "rues_fecha_actualizacion"),
                RazonCancelacion: Val(datos, "rues_razon_cancelacion"),
                RepresentacionLegal: Val(datos, "rues_representacion_legal"),
                Actividades: ParseActividades(Val(datos, "rues_actividades_json")),
                // HU #11132 — jurisdicción de la cámara de comercio.
                CamaraCiudad: Val(datos, "rues_camara_ciudad"),
                CamaraDepartamento: Val(datos, "rues_camara_departamento"),
                Placa: NombreDocumentoTramite.PlacaDe(instance));

            docs.Add(ConTipoDeRol(ruesGenerator.GenerateRuesCertificate(data), actor.ActorType));
        }

        return docs;
    }

    /// <summary>Tipo base del certificado RUES (el del comprador, retrocompatible).</summary>
    private const string TipoCertificadoRues = "certificado_rues";

    /// <summary>
    /// Reetiqueta el certificado según el rol del actor: el comprador conserva el tipo base y el resto
    /// llevan sufijo de rol. Renombra también el fichero para que el expediente no muestre dos
    /// adjuntos distintos con el mismo nombre.
    /// </summary>
    private static GeneratedDocument ConTipoDeRol(GeneratedDocument doc, string? actorType)
    {
        if (string.IsNullOrWhiteSpace(actorType)
            || string.Equals(actorType, BiometricRules.ParteComprador, StringComparison.OrdinalIgnoreCase))
        {
            return doc;
        }

        var tipo = $"{TipoCertificadoRues}_{actorType.Trim().ToLowerInvariant()}";
        return doc with
        {
            Tipo = tipo,
            Filename = doc.Filename.Replace(TipoCertificadoRues, tipo, StringComparison.Ordinal),
        };
    }

    /// <summary>
    /// Las <c>rues_*</c> de <c>field_values</c>, pero solo si pertenecen al NIT indicado. Devuelve
    /// <c>null</c> si no hay datos o si son de OTRA compañía — en ese caso el llamador consulta en vivo.
    /// </summary>
    private static Dictionary<string, string?>? DatosRuesDeLaInstancia(
        Dictionary<string, string?> fv, string nit)
    {
        var nitInstancia = Get(fv, "rues_nit")?.Trim();
        if (string.IsNullOrEmpty(nitInstancia)
            || !string.Equals(nitInstancia, nit, StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(Get(fv, "rues_razon_social")))
        {
            return null;
        }

        return fv;
    }

    private static string? Val(IReadOnlyDictionary<string, string?>? datos, string key) =>
        datos is not null && datos.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v : null;

    private static readonly JsonSerializerOptions RuesJsonOptions = new(JsonSerializerDefaults.Web);

    // HU #10589 — deserializa la lista de actividades económicas persistida como JSON compacto
    // (codigo/nombre/descripcion). Ausente o ilegible → null (la sección se pinta vacía).
    private static List<RuesActividad>? ParseActividades(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;
        try
        {
            var items = JsonSerializer.Deserialize<List<RuesActividadDto>>(json, RuesJsonOptions);
            return items?.Select(a => new RuesActividad(a.Codigo, a.Nombre, a.Descripcion)).ToList();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private sealed record RuesActividadDto(string? Codigo, string? Nombre, string? Descripcion);

    // HU #10856 — bloque de Avalúo del certificado SOAT/RTM (solo traspaso): una fila por fuente de
    // avalúo (Fasecolda/Comercial/...). Best-effort: sin handler o sin fuentes, filas en blanco.
    private async Task<AvaluoInfo?> BuildAvaluoAsync(Guid id, Guid tenantId, CancellationToken ct)
    {
        if (avaluoHandler is null)
            return new AvaluoInfo([]);

        var (result, _) = await avaluoHandler.HandleAsync(id, tenantId, ct);
        if (result is null)
            return new AvaluoInfo([]);

        var rows = result.Sources
            .Select(s => new AvaluoRow(AvaluoLabel(s.Source), FormatMoney(s.Value)))
            .ToList();
        return new AvaluoInfo(rows);
    }

    private static string AvaluoLabel(string? source) => source?.Trim().ToLowerInvariant() switch
    {
        "fasecolda" => "AVALÚO FASECOLDA",
        "mercado_libre" => "AVALÚO COMERCIAL",
        "base_gravable" => "AVALÚO BASE GRAVABLE",
        _ => string.IsNullOrWhiteSpace(source) ? "AVALÚO" : $"AVALÚO {source.Trim().ToUpperInvariant()}",
    };

    // Formato con la cultura invariante: el runtime corre en globalization-invariant mode (contenedor),
    // donde GetCultureInfo("es-CO") lanza CultureNotFoundException. Se antepone "$".
    private static string? FormatMoney(long? value) =>
        value is { } v ? "$ " + v.ToString("#,##0", CultureInfo.InvariantCulture) : null;

    /// <summary>
    /// HU #10762 — Genera el certificado RNMC desde el ÚLTIMO snapshot de preflight (los checks
    /// <c>rnmc_{rol}_*</c>), o <c>null</c> si no se ha corrido el preflight o no consultó el RNMC (p. ej.
    /// todas las partes son personas jurídicas: el RNMC solo aplica a naturales).
    /// <para>La fuente del dato es el SNAPSHOT, no field_values: la señal <c>rnmc_medida_pendiente</c> es un
    /// booleano sin el detalle por parte que exige el certificado.</para>
    /// <para>Best-effort: cualquier fallo se registra como warning y omite el certificado; nunca aborta el FUR.</para>
    /// </summary>
    /// <returns>
    /// <c>Aplica</c> distingue "el RNMC no aplica a este trámite" (⇒ el caller retira el certificado previo)
    /// de "aplicaba pero la generación falló" (⇒ se conserva el previo, que sigue siendo válido).
    /// </returns>
    private (GeneratedDocument? Doc, bool Aplica) TryGenerateRnmcCertificate(ProcedureInstance instance)
    {
        try
        {
            // FEATURE 05 — el resultado RNMC ya no vive en el snapshot del pre-vuelo, sino en el
            // field_value `rnmc_checks` que escribe la consulta RNMC dedicada del paso final.
            var fvRnmc = instance.FieldValues
                .FirstOrDefault(f => string.Equals(f.FieldKey, RunRnmcConsultHandler.FieldRnmcChecks, StringComparison.Ordinal));

            var checks = GetPreflightHandler.DeserializeChecks(fvRnmc?.ValueJson)
                .Where(c => c.Key.EndsWith("medidas_correctivas", StringComparison.Ordinal))
                .ToList();
            if (checks.Count == 0)
                return (null, false);

            var entradas = new List<RnmcCertificateEntry>(checks.Count);
            foreach (var check in checks)
            {
                var rol = RolFromCheckKey(check.Key);
                var actor = instance.Actors.FirstOrDefault(a =>
                    string.Equals(a.ActorType, rol, StringComparison.OrdinalIgnoreCase));
                entradas.Add(new RnmcCertificateEntry(
                    rol,
                    actor?.FullName ?? string.Empty,
                    actor?.DocumentNumber ?? string.Empty,
                    EstadoRnmc(check.Status),
                    check.Message));
            }

            var consultadoAt = fvRnmc?.UpdatedAt ?? fvRnmc?.CreatedAt ?? DateTimeOffset.UtcNow;
            var data = new RnmcCertificateData(
                instance.Id,
                instance.ReferenceNumber,
                consultadoAt,
                entradas,
                NombreDocumentoTramite.PlacaDe(instance));

            return (rnmcGenerator.GenerateRnmcCertificate(data), true);
        }
        catch (Exception ex)
        {
            GenerarFurLog.CertificadoRnmcFallo(logger, ex, instance.Id);
            return (null, true);
        }
    }

    /// <summary>
    /// Rol del segmento intermedio de la key del check: <c>rnmc_{rol}_{keyDelMapper}</c> (p. ej.
    /// <c>rnmc_comprador_medidas_correctivas</c>). Cubre también la key sin sufijo (<c>rnmc_{rol}</c>), que
    /// el preflight emite cuando el provider RNMC no está disponible.
    /// </summary>
    private static string RolFromCheckKey(string key)
    {
        var parts = key.Split('_', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2 ? parts[1] : string.Empty;
    }

    /// <summary>
    /// Estado del check → texto del certificado. Deliberadamente NO expone el estado crudo del preflight
    /// ni el proveedor: el certificado es un documento de cara al usuario / al OT.
    /// </summary>
    private static string EstadoRnmc(string? status) => status switch
    {
        "ok" => "SIN MEDIDAS CORRECTIVAS",
        "warn" => "CON MEDIDAS CORRECTIVAS",
        "unknown" => "SIN DATOS",
        _ => "NO VERIFICABLE",
    };

    /// <summary>
    /// Extrae y persiste la rúbrica del certificado Kyverum de un actor antes de pintar el FUR.
    /// Best-effort: no bloquea la generación.
    /// </summary>
    private async Task TryCaptureIdentitySignatureAsync(
        ProcedureInstance instance,
        string role,
        ProcedureInstanceActor? actor,
        CancellationToken ct)
    {
        if (identitySignatureCapture is null)
            return;

        var bio = await ResolveKyverumBioForActorAsync(instance, role, actor, ct);
        if (bio is null)
            return;

        try
        {
            var cert = await certClient.DownloadCertificateAsync(bio.KyverumVerificationId!, ct);
            if (cert is null || cert.Content.Length == 0)
                return;
            await identitySignatureCapture.EnsureFromPdfAsync(bio, cert.Content, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            GenerarFurLog.CertificadoDescargaFallo(logger, ex, instance.Id);
        }
    }

    internal static bool EsKyverumConId(ProcedureInstanceBiometricValidation v) =>
        v.Status == BiometricEstados.Aprobado
        && string.Equals(v.Provider, BiometricProviders.Kyverum, StringComparison.OrdinalIgnoreCase)
        && !string.IsNullOrWhiteSpace(v.KyverumVerificationId);

    /// <summary>
    /// Validación Kyverum del actor concreto (documento del sujeto). Sin actor explícito se usa el
    /// PRIMER actor del rol —su documento—, nunca «el primer bio aprobado del rol».
    /// </summary>
    /// <remarks>
    /// Bug #13194 (P4, D4) — fail-closed. Antes, sin actor (o sin documento usable) se tomaba la primera
    /// validación Kyverum aprobada del ROL sin mirar de quién era: el certificado de OTRA persona del mismo
    /// tenant podía terminar estampado en el FUR. Ahora la validación local tiene que coincidir en
    /// documento con el sujeto, y si el sujeto no tiene documento no hay certificado que descargar.
    /// </remarks>
    private async Task<ProcedureInstanceBiometricValidation?> ResolveKyverumBioForActorAsync(
        ProcedureInstance instance,
        string role,
        ProcedureInstanceActor? actor,
        CancellationToken ct)
    {
        // Bug #15224 — el documento sale de la misma validación que sella el FUR (vigente o conservada por el trámite).
        var sujetoActor = actor ?? instance.Actors
            .Where(a => string.Equals(a.ActorType, role, StringComparison.OrdinalIgnoreCase))
            .OrderBy(a => a.Ordinal)
            .FirstOrDefault();
        if (sujetoActor is null)
            return null;

        var subject = IdentitySubjectResolver.For(sujetoActor);
        if (string.IsNullOrWhiteSpace(subject.TipoDocumento) || string.IsNullOrWhiteSpace(subject.NumeroDocumento))
            return null;

        var bio = await ResolveApprovedValidationAsync(instance, sujetoActor, role, DateTimeOffset.UtcNow, ct);
        return bio is not null && EsKyverumConId(bio) ? bio : null;
    }

    /// <summary>
    /// Descarga el certificado Kyverum de un actor. Tipo de adjunto vía
    /// <see cref="IdentityCertificateAttachmentTipo"/> (base histórica + sufijo de ordinal).
    /// Devuelve documento null (sin bloquear el FUR) si no hay validación Kyverum con id, si Kyverum no tiene
    /// certificado, o si la descarga falla — en los dos últimos casos registra un warning.
    /// </summary>
    private async Task<(GeneratedDocument? Documento, bool Esperado, Guid? ValidacionId)> TryDownloadIdentityCertificateAsync(
        ProcedureInstance instance,
        string role,
        int ordinal,
        ProcedureInstanceActor? actor,
        CancellationToken ct)
    {
        var bio = await ResolveKyverumBioForActorAsync(instance, role, actor, ct);
        if (bio is null)
        {
            // Sin certificado de Kyverum para este actor: si su identidad es MANUAL, su documento es la carta de FLIT
            // (HU #14302). Provider mock / sin identidad: no hay documento que adjuntar.
            var manual = await ResolveManualBioForActorAsync(instance, role, actor, ct);
            if (manual is null)
                return (null, false, null);
            return (await TryLetterDocumentAsync(instance, role, ordinal, manual, ct), true, manual.Id);
        }

        try
        {
            var cert = await certClient.DownloadCertificateAsync(bio.KyverumVerificationId!, ct);
            if (cert is null)
            {
                GenerarFurLog.CertificadoNoDisponible(logger, bio.Id, instance.Id);
                return (null, true, bio.Id);
            }

            if (identitySignatureCapture is not null)
                await identitySignatureCapture.EnsureFromPdfAsync(bio, cert.Content, ct).ConfigureAwait(false);

            var tipo = IdentityCertificateAttachmentTipo.For(role, ordinal);
            return (new GeneratedDocument(
                tipo, NombreDocumentoTramite.Generar(tipo, instance), cert.ContentType, cert.Content), true, bio.Id);
        }
        catch (KyverumCertificateException ex)
        {
            GenerarFurLog.CertificadoDescargaFallo(logger, ex, instance.Id);
            return (null, true, bio.Id);
        }
    }

    /// <summary>
    /// Bug #15224 — un adjunto anterior a <c>SourceValidationId</c> solo se atribuye al sujeto actual si su aprobación ya existía
    /// cuando se cargó. Sin poder demostrarlo se retira: nunca queda el certificado de otra persona.
    /// </summary>
    private async Task<bool> EsAtribuibleAlSujetoAsync(
        ProcedureInstance instance, ProcedureInstanceAttachment prev, string role, IdentitySubject? sujeto, CancellationToken ct)
    {
        if (prev.SourceValidationId is not null)
            return true; // ya lo comparó EsDeOtraPersonaAsync por documento

        var actor = sujeto is null ? null : instance.Actors.FirstOrDefault(a =>
            string.Equals(a.ActorType, role, StringComparison.OrdinalIgnoreCase)
            && IdentitySubjectResolver.For(a).NumeroDocumento == sujeto.NumeroDocumento);
        if (actor is null)
            return false;

        var vigente = await ResolveApprovedValidationAsync(instance, actor, role, DateTimeOffset.UtcNow, ct);
        return vigente?.ValidatedAt is { } aprobada && aprobada <= prev.UploadedAt;
    }

    /// <summary>
    /// Bug #15224 — ¿el certificado que ya está es de alguien que ya no ocupa ese puesto? Con la validación de origen se compara
    /// su documento; en adjuntos anteriores, solo si el trámite tiene una aprobada de ese rol de una persona que ya no está.
    /// </summary>
    private async Task<bool> EsDeOtraPersonaAsync(
        ProcedureInstance instance, ProcedureInstanceAttachment prev, string role, IdentitySubject? sujeto, CancellationToken ct)
    {
        if (sujeto is null || string.IsNullOrWhiteSpace(sujeto.NumeroDocumento))
            return false;

        if (prev.SourceValidationId is { } origenId)
        {
            var origen = instance.BiometricValidations.FirstOrDefault(v => v.Id == origenId)
                ?? await repo.GetBiometricByIdAsync(origenId, ct);
            return origen is not null && !BiometricRules.DocumentoCoincide(origen, sujeto.TipoDocumento, sujeto.NumeroDocumento);
        }

        var delRol = instance.Actors
            .Where(a => string.Equals(a.ActorType, role, StringComparison.OrdinalIgnoreCase))
            .Select(IdentitySubjectResolver.For)
            .ToList();
        return instance.BiometricValidations.Any(v =>
            string.Equals(v.PartyRole, role, StringComparison.OrdinalIgnoreCase)
            && delRol.TrueForAll(s => BiometricRules.EsAprobadaDeOtraPersona(v, s.TipoDocumento, s.NumeroDocumento)));
    }

    /// <summary>
    /// HU #14302 — validación MANUAL aprobada del actor concreto (documento del sujeto), con el mismo fail-closed que
    /// <see cref="ResolveKyverumBioForActorAsync"/> (Bug #13194): sin actor se usa el PRIMER actor del rol, y sin documento usable
    /// no hay carta que adjuntar; jamás «la primera manual aprobada del rol». La identidad vigente de otro trámite o de una
    /// prevalidación (HU #10350) se referencia por documento y da la MISMA carta.
    /// </summary>
    private async Task<ProcedureInstanceBiometricValidation?> ResolveManualBioForActorAsync(
        ProcedureInstance instance,
        string role,
        ProcedureInstanceActor? actor,
        CancellationToken ct)
    {
        // Bug #15224 — el documento sale de la misma validación que sella el FUR (vigente o conservada por el trámite).
        var sujetoActor = actor ?? instance.Actors
            .Where(a => string.Equals(a.ActorType, role, StringComparison.OrdinalIgnoreCase))
            .OrderBy(a => a.Ordinal)
            .FirstOrDefault();
        if (sujetoActor is null)
            return null;

        var subject = IdentitySubjectResolver.For(sujetoActor);
        if (string.IsNullOrWhiteSpace(subject.TipoDocumento) || string.IsNullOrWhiteSpace(subject.NumeroDocumento))
            return null;

        var bio = await ResolveApprovedValidationAsync(instance, sujetoActor, role, DateTimeOffset.UtcNow, ct);
        return bio is { CorrespondeCartaIdentidad: true } ? bio : null;
    }

    /// <summary>
    /// HU #14302 — garantiza (genera si falta) la carta de una validación manual aprobada. <c>null</c> si no le corresponde o no se
    /// pudo generar: el llamador conserva la validación original y aplica su criterio de fallo.
    /// </summary>
    private Task<ProcedureInstanceBiometricValidation?> EnsureCartaDeValidacionManualAsync(
        ProcedureInstanceBiometricValidation validation, CancellationToken ct) =>
        IdentityLetterAccess.EnsureAsync(identityLetterService, repo, validation, ct);

    /// <summary>
    /// Documento de identidad de un actor con identidad MANUAL: la carta PDF de FLIT, con el MISMO tipo de adjunto que el certificado
    /// de Kyverum (<see cref="IdentityCertificateAttachmentTipo"/>), de modo que el consolidado la ordena en la misma posición
    /// (<see cref="ConsolidadoAttachmentRank"/>) y la rotula igual (<see cref="DocumentLabels"/>). Mismo criterio de fallo que el
    /// certificado de Kyverum: si no se puede obtener, warning y se omite ese actor sin bloquear el FUR.
    /// </summary>
    private async Task<GeneratedDocument?> TryLetterDocumentAsync(
        ProcedureInstance instance,
        string role,
        int ordinal,
        ProcedureInstanceBiometricValidation manual,
        CancellationToken ct)
    {
        try
        {
            var conCarta = await EnsureCartaDeValidacionManualAsync(manual, ct);
            var pdf = conCarta is null ? null : await IdentityLetterAccess.ReadPdfAsync(storage, conCarta, ct);
            if (pdf is null)
            {
                GenerarFurLog.CartaNoDisponible(logger, manual.Id, instance.Id);
                return null;
            }

            var tipo = IdentityCertificateAttachmentTipo.For(role, ordinal);
            return new GeneratedDocument(tipo, NombreDocumentoTramite.Generar(tipo, instance), "application/pdf", pdf);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            GenerarFurLog.CartaDescargaFallo(logger, ex, instance.Id);
            return null;
        }
    }

    /// <summary>
    /// HU #11198 (AC3) — nombres de respaldo del directorio, por rol, SOLO para las partes jurídicas cuyo
    /// trámite no registró el nombre del representante. Si el trámite lo trae, no se consulta nada: el
    /// dato del trámite es el que manda (AC1/AC2) y una consulta de más solo abriría la puerta a que el
    /// directorio termine ganando por accidente.
    /// </summary>
    private async Task<IReadOnlyDictionary<string, string>?> ResolverNombresDelDirectorioAsync(
        ProcedureInstance instance, string[] roles, CancellationToken ct)
    {
        Dictionary<string, string>? nombres = null;

        foreach (var rol in roles)
        {
            var actor = instance.Actors.FirstOrDefault(a =>
                string.Equals(a.ActorType, rol, StringComparison.OrdinalIgnoreCase));
            if (actor is null)
                continue;

            var esJuridica = ActorPersonTypes.IsJuridical(actor.PersonType)
                || string.Equals(actor.DocumentType, "NIT", StringComparison.OrdinalIgnoreCase);
            if (!esJuridica)
                continue;

            var (_, _, rl) = ParseActorMetadata(actor.Metadata);
            if (!string.IsNullOrWhiteSpace(rl?.NombreCompleto))
                continue; // El trámite lo trae: no hay nada que respaldar.

            var nombre = await _representanteDirectory.BuscarNombreRepresentanteAsync(
                instance.TenantId, actor.DocumentNumber, rl?.TipoDocumento, rl?.NumeroDocumento, ct);
            if (string.IsNullOrWhiteSpace(nombre))
                continue;

            nombres ??= [];
            nombres[rol] = nombre;
        }

        return nombres;
    }

    private static IEnumerable<(string Role, string Key, ProcedureInstanceActor? Actor)> SignatureSlots(
        ProcedureInstance instance, IEnumerable<string> roles)
    {
        foreach (var role in roles)
        {
            var actors = instance.Actors
                .Where(a => string.Equals(a.ActorType, role, StringComparison.OrdinalIgnoreCase))
                .OrderBy(a => a.Ordinal)
                .ToList();
            if (actors.Count == 0)
            {
                yield return (role, role, null);
                continue;
            }

            foreach (var actor in actors)
                yield return (role, FurOverlayPartyKey.For(role, actor.Ordinal), actor);
        }
    }

    private static void AddParte(
        List<DocumentParte> partes,
        ProcedureInstance instance,
        string rol,
        IReadOnlyDictionary<string, string>? nombresRlDirectorio = null,
        IReadOnlyDictionary<ProcedureInstanceActor, DriverNames>? desgloses = null)
    {
        var actors = instance.Actors
            .Where(x => string.Equals(x.ActorType, rol, StringComparison.OrdinalIgnoreCase))
            .OrderBy(x => x.Ordinal)
            .ToList();
        if (actors.Count == 0)
        {
            AppendParte(partes, rol, null, nombresRlDirectorio, null);
            return;
        }

        foreach (var a in actors)
            AppendParte(partes, rol, a, nombresRlDirectorio, desgloses?.GetValueOrDefault(a));
    }

    private static void AppendParte(
        List<DocumentParte> partes,
        string rol,
        ProcedureInstanceActor? a,
        IReadOnlyDictionary<string, string>? nombresRlDirectorio,
        DriverNames? desglose)
    {
        var (ciudad, direccion, rl) = ParseActorMetadata(a?.Metadata);
        // HU #10688 — persona jurídica (tipo juridical o documento NIT): la razón social no se trocea en el FUR.
        var esJuridica = ActorPersonTypes.IsJuridical(a?.PersonType)
            || string.Equals(a?.DocumentType, "NIT", StringComparison.OrdinalIgnoreCase);
        partes.Add(new DocumentParte(
            rol,
            a?.FullName,
            a?.DocumentNumber,
            a?.Email,
            string.IsNullOrWhiteSpace(a?.DocumentType) ? null : a.DocumentType.Trim(),
            string.IsNullOrWhiteSpace(a?.Phone) ? null : a.Phone.Trim(),
            direccion,
            ciudad,
            esJuridica,
            // ADR-0036 (HU #10914/#10915) — representante legal del mandante (solo persona jurídica).
            // HU #11198 — el nombre lo manda SIEMPRE el trámite; el directorio es solo respaldo para
            // cuando el trámite no lo trajo (AC3). Este es el punto ÚNICO donde se arma la parte, así que
            // el mandato, la compraventa, la solicitud y el FUR quedan consistentes por construcción (AC4).
            RepresentanteLegalNombre: Trim(rl?.NombreCompleto)
                ?? (nombresRlDirectorio is not null && nombresRlDirectorio.TryGetValue(rol, out var respaldo)
                    ? Trim(respaldo)
                    : null),
            RepresentanteLegalTipoDoc: Trim(rl?.TipoDocumento),
            RepresentanteLegalDocumento: Trim(rl?.NumeroDocumento),
            Ordinal: a?.Ordinal > 0 ? a.Ordinal : 1,
            OwnershipPercentage: a?.OwnershipPercentage,
            Desglose: desglose));
    }

    private static string? Trim(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static readonly JsonSerializerOptions ActorMetadataJson = new(JsonSerializerDefaults.Web);

    private static (string? Ciudad, string? Direccion, ActorMetadataRl? RepresentanteLegal) ParseActorMetadata(string? metadata)
    {
        if (string.IsNullOrWhiteSpace(metadata) || metadata == "{}")
            return (null, null, null);
        try
        {
            var m = JsonSerializer.Deserialize<ActorMetadataDto>(metadata, ActorMetadataJson);
            return (m?.Ciudad, m?.Direccion, m?.RepresentanteLegal);
        }
        catch (JsonException)
        {
            return (null, null, null);
        }
    }

    /// <summary>
    /// Bug #11613 — rellena EN MEMORIA las claves <c>transit_office_id/code/name/city</c> desde la
    /// COLUMNA <c>instance.TransitOfficeId</c> cuando el trámite tiene organismo pero nunca escribió las
    /// claves (borradores creados con OT explícito o resuelto por nombre, p. ej. los originados en ICT).
    ///
    /// <para>Devuelve <c>true</c> solo si quedó un <c>transit_office_code</c> utilizable. Si la columna
    /// está vacía, o el OT ya no está habilitado para la empresa / está inactivo en el catálogo, NO se
    /// inventa nada: el gate sigue devolviendo <c>organismo_requerido</c> (misma regla que
    /// <c>PreflightCommand.AutoBindTransitOfficeForTraspasoAsync</c>).</para>
    ///
    /// <para><b>No escribe <c>field_values</c> a propósito.</b> El trigger
    /// <c>tramites.trg_field_value_immutable</c> prohíbe insertar/actualizar/borrar filas de un trámite
    /// radicado (solo deja borrador, rechazado con subsanación activa y unas claves puntuales del flujo
    /// de placa), y este camino corre justamente sobre trámites radicados: el INSERT abortaba la
    /// transacción y tumbaba también el documento recién generado. Los valores viajan por
    /// <paramref name="fv"/>, el diccionario que alimenta a los generadores, y mueren con la petición.
    /// La consecuencia asumida es que los demás lectores de la clave (checklist, config de mandato por
    /// OT) siguen sin verla; leen la columna o vuelven a pasar por aquí.</para>
    ///
    /// <para>Nunca pisa un valor ya presente en <paramref name="fv"/>: lo que capturó el operador manda.</para>
    /// </summary>
    private async Task<bool> RellenarOrganismoEnMemoriaAsync(
        ProcedureInstance instance,
        Guid tenantId,
        Dictionary<string, string?> fv,
        CancellationToken ct)
    {
        if (instance.TransitOfficeId is not { } officeId || officeId == Guid.Empty)
            return false;

        var office = await _transitOfficeResolver.ResolveEnabledByIdAsync(tenantId, officeId, ct);
        if (office is null || string.IsNullOrWhiteSpace(office.Code))
            return false;

        var rellenadas = 0;

        void Rellenar(string key, string? value)
        {
            if (string.IsNullOrWhiteSpace(value) || !string.IsNullOrWhiteSpace(Get(fv, key)))
                return;

            fv[key] = value;
            rellenadas++;
        }

        Rellenar("transit_office_id", office.Id.ToString());
        Rellenar(TransitOfficeFieldKeys.Code, office.Code);
        Rellenar(TransitOfficeFieldKeys.Name, office.Name);
        Rellenar(TransitOfficeFieldKeys.City, office.CityCode);
        Rellenar(TransitOfficeFieldKeys.CityName, office.CityName);

        // Solo se traza si de verdad se rellenó algo: un OT resuelto sin Name/CityCode y con el resto
        // de claves ya presentes no es un relleno, y el log dejaba de distinguir un caso del otro.
        if (rellenadas > 0)
            GenerarFurLog.OrganismoRellenadoDesdeInstancia(logger, instance.Id, office.Id);

        return !string.IsNullOrWhiteSpace(Get(fv, TransitOfficeFieldKeys.Code));
    }

    private sealed record ActorMetadataDto(string? Ciudad, string? Direccion, ActorMetadataRl? RepresentanteLegal);

    /// <summary>Subconjunto del representante legal leído de <c>actor.metadata</c> (ADR-0036).</summary>
    private sealed record ActorMetadataRl(string? TipoDocumento, string? NumeroDocumento, string? NombreCompleto);

    private static DateTime? ParseFechaTramite(string? raw) => FechaTramiteParser.Parse(raw);

    private static string? Get(Dictionary<string, string?> fv, string key) =>
        fv.TryGetValue(key, out var v) ? v : null;

    /// <summary>
    /// HU #10973 — presentación del estado del SOAT en el certificado. La llave <c>soat_estado</c> es
    /// ante todo el GATE de aprobación del OT, así que se persiste en el vocabulario de
    /// <see cref="SoatGate"/> (minúscula); aquí se sube a mayúscula solo para imprimir.
    /// <para><c>unknown</c> significa "el RUNT no reportó estado": se imprime EN BLANCO en vez de la
    /// palabra "unknown", coherente con la regla de HU #10856 (valor ausente ⇒ celda vacía).</para>
    /// Cualquier otro valor se imprime tal cual en mayúscula, lo que conserva legibles los trámites
    /// previos a esta HU (que guardaron el crudo del RUNT, p. ej. "VIGENTE").
    /// </summary>
    private static string? EstadoSoatDisplay(string? estado)
    {
        var v = estado?.Trim();
        if (string.IsNullOrEmpty(v) || string.Equals(v, SoatGate.Unknown, StringComparison.OrdinalIgnoreCase))
            return null;

        return v.ToUpperInvariant();
    }

    // Devuelve el snapshot RUNT si existe (no vacío); si no, cae al valor efectivo. Se usa para imprimir
    // el dato original del vehículo en el FUR aunque exista una transformación declarada en el efectivo.
    private static string? RuntOrEffective(Dictionary<string, string?> fv, string runtKey, string effectiveKey)
    {
        var runt = Get(fv, runtKey);
        return string.IsNullOrWhiteSpace(runt) ? Get(fv, effectiveKey) : runt;
    }
}

/// <summary>Logging source-generated (CA1848) de la generación del FUR. No incluye PII ni secretos.</summary>
internal static partial class GenerarFurLog
{
    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Regenerar mandato (HU #14547): no se pudo guardar el mandato del trámite {InstanceId} en el almacenamiento; no cambió nada.")]
    public static partial void MandatoNoGuardado(ILogger logger, Exception ex, Guid instanceId);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Kyverum no tiene certificado para la validación {ValidationId} (instancia {InstanceId}); se omite del expediente.")]
    public static partial void CertificadoNoDisponible(ILogger logger, Guid validationId, Guid instanceId);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "No se pudo descargar el certificado de identidad de Kyverum (instancia {InstanceId}); se omite del expediente sin bloquear el FUR.")]
    public static partial void CertificadoDescargaFallo(ILogger logger, Exception ex, Guid instanceId);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "La carta de identidad de la validación manual {ValidationId} (instancia {InstanceId}) no está disponible; se omite del expediente sin bloquear el FUR.")]
    public static partial void CartaNoDisponible(ILogger logger, Guid validationId, Guid instanceId);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "No se pudo adjuntar la carta de identidad de una validación manual (instancia {InstanceId}); se omite del expediente sin bloquear el FUR.")]
    public static partial void CartaDescargaFallo(ILogger logger, Exception ex, Guid instanceId);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "No se pudo leer el artefacto de la firma del baúl (instancia {InstanceId}); la parte cae al sello de texto sin bloquear el FUR.")]
    public static partial void FirmaBaulNoDisponible(ILogger logger, Exception ex, Guid instanceId);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "No se pudo generar el certificado RNMC (instancia {InstanceId}); se omite del expediente sin bloquear el FUR.")]
    public static partial void CertificadoRnmcFallo(ILogger logger, Exception ex, Guid instanceId);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Sin datos de registro del RUES para un actor jurídico (instancia {InstanceId}); se omite su certificado en vez de emitirlo en blanco.")]
    public static partial void CertificadoRuesSinDatos(ILogger logger, Guid instanceId);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "El trámite {InstanceId} tenía organismo en la columna pero no en field_values; se rellenaron las claves transit_office_* desde el OT {TransitOfficeId} (Bug #11613).")]
    public static partial void OrganismoRellenadoDesdeInstancia(ILogger logger, Guid instanceId, Guid transitOfficeId);

    // HU #11305 — se retiró CertificadoRuesConsultaEnVivo junto con la consulta que registraba. Esa
    // traza existía para medir cuántos trámites obligaban a pagar una consulta al generar el PDF y
    // poder apagarla al llegar a cero; el PO decidió apagarla sin esperar (D4), porque el contador no
    // iba a bajar: lo alimentaba el caso de la precarga del directorio, que se conserva (D1).
}
