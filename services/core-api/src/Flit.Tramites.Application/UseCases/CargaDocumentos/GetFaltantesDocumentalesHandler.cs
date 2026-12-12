using Flit.Tramites.Application.Ocr;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.ExternalSync;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Catalog;
using Flit.Tramites.Domain.Tramites.Services;
using Flit.Tramites.Domain.Tramites.ValueObjects;

namespace Flit.Tramites.Application.UseCases.CargaDocumentos;

/// <summary>
/// Épica #14676 (HU #14992, ADR-0100) — consulta de faltantes documentales de hasta 100 trámites en una sola llamada, de
/// SOLO LECTURA. Compone las cuatro fuentes que hoy están dispersas, sin modificar ninguna:
/// <list type="number">
///   <item><b>Checklist</b>: <see cref="ChecklistMatrixCompleteness"/> (matriz viva del gestor + reglas condicionales).</item>
///   <item><b>Prenda y gravámenes</b>: decisiones vigentes + <see cref="PrendaDecision.DocTipoFor"/>; sin decisión pero con
///   gravamen del RUNT (<see cref="ProcedureTypeLayers.ExigeDecisionDePrenda"/>) el documento sale NO cargable (Bug #13240:
///   un <c>prenda_*</c> subido sin decisión vigente se borra en el siguiente guardado de prenda).</item>
///   <item><b>Transformaciones</b>: banderas <c>cambio_*</c> de los field_values (color y combustible son opcionales en la UI).</item>
///   <item><b>Cámara de Comercio / escritura</b> por rol del actor: <see cref="CamaraComercioRequirementResolver"/>.</item>
/// </list>
/// <para><b>Visibilidad y estado</b> los decide <see cref="ResolverTramitesCargablesHandler"/>: un id fuera del alcance es
/// «no encontrado», indistinguible de uno inexistente; un trámite que no admite cambios sale en <c>NoDisponibles</c> y no se calcula.</para>
/// <para><b>Sin N+1:</b> el grafo y las prendas se leen en bloque (<see cref="ICargaDocumentosFaltantesReader"/>); la matriz
/// documental y el catálogo de tipos de sistema se memorizan por llamada. Excepción declarada: la Cámara/escritura de actores
/// persona jurídica depende del resolver existente (directorio de escrituras y baúl de firmas, que consultan por actor); se
/// memoriza por actores iguales, de modo que cuesta por trámites con personas jurídicas DISTINTAS, no por trámite.</para>
/// </summary>
public sealed class GetFaltantesDocumentalesHandler(
    ResolverTramitesCargablesHandler cargables,
    ICargaDocumentosFaltantesReader lector,
    CamaraComercioRequirementResolver camara,
    IResolvedChecklistMatrixProvider? matrixProvider = null,
    IDocumentTypeCatalog? documentTypes = null)
{
    /// <summary>Tope de trámites por consulta (contrato funcional, ADR-0100 §10).</summary>
    public const int MaxTramites = 100;

    public const string MotivoSinDecisionPrenda = "Primero define la decisión de prenda en el trámite.";
    public const string MotivoTipoNoCargable = "Este tipo de documento no se puede cargar aquí.";

    private const string DocSoporteColor = "soporte_cambio_color";
    private const string DocSoporteCombustible = "soporte_conversion_combustible";
    private const string DocFacturaCarroceria = "factura_carroceria";

    public async Task<FaltantesDocumentalesResponse> HandleAsync(
        CargaDocumentosPrincipal principal,
        IReadOnlyCollection<Guid> instanceIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(instanceIds);

        var pedidos = instanceIds.Where(i => i != Guid.Empty).Distinct().Count();
        if (pedidos > MaxTramites)
            throw new ExcedeTopeTramitesException(pedidos, MaxTramites);

        var resueltos = await cargables.HandleAsync(principal, instanceIds, ct).ConfigureAwait(false);
        if (resueltos.Elegibles.Count == 0)
            return new FaltantesDocumentalesResponse([], resueltos.NoDisponibles);

        var calculo = await CalcularParaElegiblesAsync(
            resueltos.Elegibles, cruzaTenants: principal.Perfil == CargaDocumentosPerfil.Ot, ct).ConfigureAwait(false);
        return new FaltantesDocumentalesResponse(calculo.Items, [.. resueltos.NoDisponibles, .. calculo.NoEncontrados]);
    }

    /// <summary>
    /// HU #15001 — el mismo cálculo para trámites que YA fueron resueltos como elegibles (visibles y editables): lo usa el worker
    /// del lote, que no tiene principal ni JWT y trabaja sobre el conjunto congelado al crear el lote. Una sola lectura en bloque
    /// para todos los trámites (sin N+1). Devuelve además cuántas decisiones de prenda VIGENTES tiene cada trámite, que el
    /// clasificador necesita para distinguir «prenda sin decisión» de «el trámite no lo necesita».
    /// </summary>
    public async Task<FaltantesLoteCalculo> CalcularParaElegiblesAsync(
        IReadOnlyList<ProcedureInstanceRef> elegibles,
        bool cruzaTenants,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(elegibles);
        if (elegibles.Count == 0)
            return new FaltantesLoteCalculo([], [], new Dictionary<Guid, int>());

        var datos = await lector.LeerAsync(elegibles, cruzaTenants, ct).ConfigureAwait(false);
        var datosPorId = datos.GroupBy(d => d.Instancia.Id).ToDictionary(g => g.Key, g => g.First());

        // Memorias por llamada: la matriz es la misma para todos los trámites del mismo tipo y organismo.
        var catalogo = documentTypes is null ? null : new CatalogoMemorizado(documentTypes);
        var completitud = new ChecklistMatrixCompleteness(
            matrixProvider is null ? null : new MatrizMemorizada(matrixProvider), catalogo);
        var camaraMemo = new Dictionary<string, IReadOnlyList<CamaraComercioRequirement>>(StringComparer.Ordinal);

        var items = new List<TramiteFaltantesDto>(elegibles.Count);
        var noEncontrados = new List<TramiteNoDisponible>();
        var prendas = new Dictionary<Guid, int>();
        foreach (var elegible in elegibles)
        {
            // Visible y elegible pero sin lectura (borrado entre una consulta y otra): falla cerrado como «no encontrado».
            if (!datosPorId.TryGetValue(elegible.Id, out var dato))
            {
                noEncontrados.Add(new TramiteNoDisponible(
                    elegible.Id, CargaDocumentosNoDisponible.NoEncontrado, CargaDocumentosNoDisponible.MotivoNoEncontrado));
                continue;
            }

            prendas[elegible.Id] = dato.PrendasVigentes.Count;
            items.Add(await CalcularAsync(dato, completitud, catalogo, camaraMemo, ct).ConfigureAwait(false));
        }

        return new FaltantesLoteCalculo(items, noEncontrados, prendas);
    }

    private async Task<TramiteFaltantesDto> CalcularAsync(
        TramiteParaFaltantes dato,
        ChecklistMatrixCompleteness completitud,
        CatalogoMemorizado? catalogo,
        Dictionary<string, IReadOnlyList<CamaraComercioRequirement>> camaraMemo,
        CancellationToken ct)
    {
        var instancia = dato.Instancia;
        var efectivos = instancia.AdjuntosEfectivos().ToList();
        var cargados = new HashSet<string>(efectivos.Select(a => a.Tipo), StringComparer.OrdinalIgnoreCase);

        // El orden de las fuentes es el de prioridad cuando un mismo documento lo exigen dos: gana la más específica.
        var propios = new List<FaltanteDocumentalDto>();
        propios.AddRange(Transformaciones(instancia, cargados));
        propios.AddRange(Prenda(dato, cargados));
        propios.AddRange(await CamaraYEscrituraAsync(instancia, cargados, camaraMemo, ct).ConfigureAwait(false));

        var tomados = new HashSet<string>(propios.Select(p => p.DocTipo), StringComparer.OrdinalIgnoreCase);
        var checklist = await ChecklistAsync(instancia, completitud, cargados, ct).ConfigureAwait(false);

        var faltantes = new List<FaltanteDocumentalDto>(checklist.Count + propios.Count);
        foreach (var c in checklist)
        {
            if (!tomados.Contains(c.DocTipo))
                faltantes.Add(c);
        }

        faltantes.AddRange(propios);

        // La subida acepta los tipos de AttachmentRules ∪ los del catálogo activo (AttachmentValidator): lo demás no se carga.
        for (var i = 0; i < faltantes.Count; i++)
        {
            if (faltantes[i].CargableEnLote && !await TipoAceptadoAsync(faltantes[i].DocTipo, catalogo, ct).ConfigureAwait(false))
                faltantes[i] = faltantes[i] with { CargableEnLote = false, MotivoNoCargable = MotivoTipoNoCargable };
        }

        // Solo los tipos que un usuario puede cargar (no el FUR ni el consolidado): son los que se pueden reemplazar.
        var yaCargados = new List<DocumentoYaCargadoDto>();
        foreach (var a in efectivos)
        {
            if (await TipoAceptadoAsync(a.Tipo, catalogo, ct).ConfigureAwait(false))
                yaCargados.Add(new DocumentoYaCargadoDto(
                    a.Tipo, a.Id, a.Filename, a.Source, ExternalAttachmentRules.IsFromProvider(a.Provider)));
        }

        return new TramiteFaltantesDto(
            instancia.Id,
            instancia.TypeCode,
            instancia.ReferenceNumber,
            instancia.Plate,
            instancia.Vin,
            instancia.Status,
            faltantes,
            yaCargados);
    }

    // ── (1) Checklist ───────────────────────────────────────────────────────────────────────────────────────────────

    private static async Task<List<FaltanteDocumentalDto>> ChecklistAsync(
        ProcedureInstance instancia,
        ChecklistMatrixCompleteness completitud,
        HashSet<string> cargados,
        CancellationToken ct)
    {
        var resultado = await completitud.TryComputeAsync(instancia, instancia.TenantId, ct).ConfigureAwait(false)
            ?? ChecklistEngine.ComputeConditional(
                instancia.TypeCode,
                ChecklistEstadoJson.Parse(instancia.ChecklistEstado),
                [.. cargados],
                TramiteDocumentContextMapper.From(instancia),
                ConditionalDocumentRules.For(instancia.TypeCode));

        var salida = new List<FaltanteDocumentalDto>();
        if (resultado is null)
            return salida;

        foreach (var c in resultado.Items)
        {
            if (c.Satisfecho || string.IsNullOrWhiteSpace(c.Item.DocTipo) || cargados.Contains(c.Item.DocTipo))
                continue;

            // El soporte de color y de combustible lo trata la UI como opcional aunque la matriz lo marque obligatorio.
            var obligatorio = c.Item.Obligatorio && !EsSoporteOpcionalDeUi(c.Item.DocTipo);
            salida.Add(Faltante(c.Item.DocTipo, c.Item.Label, obligatorio, FaltanteOrigen.Checklist));
        }

        return salida;
    }

    // ── (3) Transformaciones ────────────────────────────────────────────────────────────────────────────────────────

    private static List<FaltanteDocumentalDto> Transformaciones(ProcedureInstance instancia, HashSet<string> cargados)
    {
        var salida = new List<FaltanteDocumentalDto>();
        void Agregar(string bandera, string docTipo, string label, bool obligatorio)
        {
            if (LeerBool(instancia, bandera) && !cargados.Contains(docTipo))
                salida.Add(Faltante(docTipo, label, obligatorio, FaltanteOrigen.Transformacion));
        }

        // Carrocería: la factura es obligatoria (RF33, ConditionalDocumentRules). Color y combustible: opcionales en la UI.
        Agregar("cambio_carroceria", DocFacturaCarroceria, "Factura de carrocería", obligatorio: true);
        Agregar("cambio_color", DocSoporteColor, "Soporte del cambio de color", obligatorio: false);
        Agregar("cambio_combustible", DocSoporteCombustible, "Soporte de la conversión de combustible", obligatorio: false);
        return salida;
    }

    // ── (2) Prenda y gravámenes ─────────────────────────────────────────────────────────────────────────────────────

    private static List<FaltanteDocumentalDto> Prenda(TramiteParaFaltantes dato, HashSet<string> cargados)
    {
        var salida = new List<FaltanteDocumentalDto>();
        var instancia = dato.Instancia;
        var tipo = instancia.ProcedureType;
        var perfil = ProcedureTypeGateProfile.FromJson(tipo?.GateProfile);
        if (!perfil.AdmiteDimensionDePrenda(tipo?.Family, tipo?.Code))
            return salida;

        foreach (var vigente in dato.PrendasVigentes)
        {
            // omitir / sin_prenda no piden documento (DocTipoFor = null).
            if (PrendaDecision.DocTipoFor(vigente.Decision) is { } docTipo && !cargados.Contains(docTipo)
                && salida.All(s => !string.Equals(s.DocTipo, docTipo, StringComparison.OrdinalIgnoreCase)))
            {
                salida.Add(Faltante(docTipo, EtiquetaPrenda(docTipo), true, FaltanteOrigen.Prenda));
            }
        }

        if (dato.PrendasVigentes.Count == 0
            && ProcedureTypeLayers.ExigeDecisionDePrenda(
                perfil, tipo?.Family, tipo?.Code, RuntGravamenSignal.Reporta(instancia.FieldValues)))
        {
            // Hay gravamen y nadie decidió qué hacer: aún no se sabe QUÉ documento de prenda corresponde, y cargarlo sin
            // decisión vigente lo pierde en el siguiente guardado (Bug #13240). Se informa, pero no se carga en lote.
            salida.Add(Faltante(
                PrendaDocTipos.Registro, "Documento de prenda", true, FaltanteOrigen.Gravamen,
                cargable: false, motivo: MotivoSinDecisionPrenda));
        }

        return salida;
    }

    private static string EtiquetaPrenda(string docTipo) => docTipo switch
    {
        PrendaDocTipos.Solicitud => "Solicitud de prenda",
        PrendaDocTipos.Registro => "Registro de prenda",
        PrendaDocTipos.Levantamiento => "Levantamiento de prenda",
        _ => "Documento de prenda",
    };

    // ── (4) Cámara de Comercio y escritura por rol del actor ───────────────────────────────────────────────────────

    private async Task<List<FaltanteDocumentalDto>> CamaraYEscrituraAsync(
        ProcedureInstance instancia,
        HashSet<string> cargados,
        Dictionary<string, IReadOnlyList<CamaraComercioRequirement>> memo,
        CancellationToken ct)
    {
        var salida = new List<FaltanteDocumentalDto>();
        var juridicos = instancia.Actors
            .Where(a => string.Equals(a.DocumentType, "NIT", StringComparison.OrdinalIgnoreCase)
                        && !string.IsNullOrWhiteSpace(a.DocumentNumber))
            .ToList();
        if (juridicos.Count == 0)
            return salida;

        // Los mismos actores jurídicos (rol, NIT y representante) dan el mismo requisito: se consulta una vez.
        var clave = string.Join(
            '|',
            instancia.TenantId.ToString("N"),
            string.Join(
                ';',
                juridicos.OrderBy(a => a.ActorType, StringComparer.Ordinal).ThenBy(a => a.Ordinal)
                    .Select(a => $"{a.ActorType}:{a.DocumentNumber}:{a.EsRepresentanteLegal}:{a.Metadata}")));
        if (!memo.TryGetValue(clave, out var requisitos))
        {
            requisitos = await camara.ResolveAsync(instancia.TenantId, instancia.Actors, ct).ConfigureAwait(false);
            memo[clave] = requisitos;
        }

        foreach (var r in requisitos.Where(r => r.EsObligatorio))
        {
            var rol = r.Rol.Trim().ToLowerInvariant();
            if (!cargados.Contains(r.Tipo))
                salida.Add(Faltante(r.Tipo, $"Certificado de Cámara de Comercio ({rol})", true, FaltanteOrigen.CamaraComercio));

            // Sin firma o sin escritura vigente de la compañía, el representante puede cargar su escritura (opcional).
            var escritura = EscrituraRepresentanteTipo(rol);
            if (escritura is not null && !cargados.Contains(escritura))
                salida.Add(Faltante(escritura, $"Escritura del representante legal ({rol})", false, FaltanteOrigen.Escritura));
        }

        return salida;
    }

    /// <summary>Código de la escritura cargada por el gestor, por rol (el código sin sufijo es el del comprador).</summary>
    private static string? EscrituraRepresentanteTipo(string rol) => rol switch
    {
        "vendedor" => "escritura_representante_vendedor",
        "comprador" => "escritura_representante",
        "locatario" => "escritura_representante_locatario",
        _ => null,
    };

    // ── Utilidades ──────────────────────────────────────────────────────────────────────────────────────────────────

    private static FaltanteDocumentalDto Faltante(
        string docTipo, string label, bool obligatorio, string origen, bool cargable = true, string? motivo = null)
    {
        return new FaltanteDocumentalDto(
            docTipo,
            label,
            obligatorio,
            origen,
            cargable,
            cargable ? null : motivo,
            $"{docTipo}.pdf",
            DocumentOcrPrompts.IsSupported(docTipo));
    }

    private static async Task<bool> TipoAceptadoAsync(string docTipo, CatalogoMemorizado? catalogo, CancellationToken ct)
    {
        if (AttachmentRules.ValidTipos.Contains(docTipo))
            return true;
        return catalogo is not null && await catalogo.GetRuleAsync(docTipo, ct).ConfigureAwait(false) is not null;
    }

    private static bool EsSoporteOpcionalDeUi(string docTipo) =>
        string.Equals(docTipo, DocSoporteColor, StringComparison.OrdinalIgnoreCase)
        || string.Equals(docTipo, DocSoporteCombustible, StringComparison.OrdinalIgnoreCase);

    private static bool LeerBool(ProcedureInstance instancia, string fieldKey) =>
        instancia.FieldValues.Any(f =>
            string.Equals(f.FieldKey, fieldKey, StringComparison.OrdinalIgnoreCase)
            && string.Equals(f.ValueText, "true", StringComparison.OrdinalIgnoreCase));

    // ── Memorias por llamada ────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>La matriz documental no cambia entre los trámites de un mismo tipo y organismo: una lectura por combinación.</summary>
    private sealed class MatrizMemorizada(IResolvedChecklistMatrixProvider interno) : IResolvedChecklistMatrixProvider
    {
        private readonly Dictionary<(Guid, Guid?), IReadOnlyList<ResolvedChecklistDoc>> _memo = [];

        public async Task<IReadOnlyList<ResolvedChecklistDoc>> GetForAsync(
            Guid procedureTypeId, Guid? transitOfficeId, CancellationToken cancellationToken = default)
        {
            if (!_memo.TryGetValue((procedureTypeId, transitOfficeId), out var matriz))
            {
                matriz = await interno.GetForAsync(procedureTypeId, transitOfficeId, cancellationToken).ConfigureAwait(false);
                _memo[(procedureTypeId, transitOfficeId)] = matriz;
            }

            return matriz;
        }
    }

    /// <summary>Los códigos de documentos generados por el sistema son los mismos para todos los trámites de la llamada.</summary>
    private sealed class CatalogoMemorizado(IDocumentTypeCatalog interno) : IDocumentTypeCatalog
    {
        private readonly Dictionary<string, DocumentTypeRule?> _reglas = new(StringComparer.OrdinalIgnoreCase);
        private IReadOnlySet<string>? _generados;

        public async Task<DocumentTypeRule?> GetRuleAsync(string tipo, CancellationToken ct = default)
        {
            if (!_reglas.TryGetValue(tipo, out var regla))
            {
                regla = await interno.GetRuleAsync(tipo, ct).ConfigureAwait(false);
                _reglas[tipo] = regla;
            }

            return regla;
        }

        public async Task<IReadOnlySet<string>> ListSystemGeneratedCodesAsync(CancellationToken ct = default) =>
            _generados ??= await interno.ListSystemGeneratedCodesAsync(ct).ConfigureAwait(false);
    }
}
