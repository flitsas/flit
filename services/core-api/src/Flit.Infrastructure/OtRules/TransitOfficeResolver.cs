using System.Text;
using System.Text.RegularExpressions;
using Flit.Admin.Domain.Companies.TransitOffices;
using Flit.Infrastructure.Persistence;
using Flit.Tramites.Domain.Integration;
using Microsoft.EntityFrameworkCore;

namespace Flit.Infrastructure.OtRules;

/// <summary>
/// Implementación del puerto <see cref="ITransitOfficeResolver"/> (B11, HU #10659): resuelve el OT
/// habilitado de la empresa por su nombre RUNT usando la MISMA lógica que
/// <c>GET /api/v1/tramites/transit-offices</c> — los grants vigentes del tenant
/// (<see cref="ITransitGrantRepository"/>) resueltos contra el catálogo
/// (<see cref="ITransitOfficeCatalog"/>).
///
/// El RUNT/Verifik solo devuelve el NOMBRE del organismo (no el código DIVIPOLA), así que el amarre
/// del OT destino en traspaso es por nombre. El match es TOLERANTE: normaliza ambos lados —minúsculas,
/// tildes, y espacios colapsados— para que "SABANETA", "Sabaneta" o "  Sabaneta " casen con el nombre
/// catalogado. Sin normalizar, una diferencia mínima dejaba <c>transit_office_id</c> sin fijar y las
/// políticas por-OT (RNMC, restricciones, bloqueo) no aplicaban aunque el OT fuera el correcto.
/// </summary>
internal sealed class TransitOfficeResolver : ITransitOfficeResolver
{
    private static readonly Regex WhitespaceRegex = new(@"\s+", RegexOptions.Compiled);

    private readonly IEffectiveTransitOfficeListResolver _effectiveList;
    private readonly ITransitOfficeCatalog _catalog;

    private readonly FlitDbContext? _context;

    public TransitOfficeResolver(
        IEffectiveTransitOfficeListResolver effectiveList,
        ITransitOfficeCatalog catalog,
        FlitDbContext? context = null)
    {
        _effectiveList = effectiveList ?? throw new ArgumentNullException(nameof(effectiveList));
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _context = context;
    }

    /// <summary>
    /// Busca el nombre RUNT en <c>catalogs.transit_offices</c> SIN filtrar por activo ni por grant.
    /// El catálogo es global (sin tenant_id/RLS). Sin contexto de BD (tests) cae al catálogo activo.
    /// </summary>
    public async Task<bool> ExistsInCatalogByNameAsync(
        string transitOfficeName,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(transitOfficeName))
        {
            return false;
        }

        var target = NormalizeName(transitOfficeName);
        if (_context is null)
        {
            return _catalog.All.Any(o => NormalizeName(o.Name) == target);
        }

        var names = await _context.TransitOffices
            .AsNoTracking()
            .Select(o => o.Name)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return names.Any(n => NormalizeName(n) == target);
    }

    public async Task<ResolvedTransitOffice?> ResolveEnabledByNameAsync(
        Guid tenantId,
        string transitOfficeName,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(transitOfficeName))
        {
            return null;
        }

        var enabledIds = await _effectiveList
            .ListEffectiveOfficeIdsAsync(tenantId, cancellationToken)
            .ConfigureAwait(false);

        var target = NormalizeName(transitOfficeName);
        var match = enabledIds
            .Select(_catalog.GetById)
            .FirstOrDefault(o => o is not null && NormalizeName(o.Name) == target);

        return match is null
            ? null
            : new ResolvedTransitOffice(match.Id, match.Code, match.Name, match.CityCode, match.CityName);
    }

    public Task<ResolvedTransitOffice?> FindInCatalogByIdAsync(
        Guid transitOfficeId,
        CancellationToken cancellationToken = default)
    {
        var entry = _catalog.GetById(transitOfficeId);
        return Task.FromResult(entry is null
            ? null
            : new ResolvedTransitOffice(entry.Id, entry.Code, entry.Name, entry.CityCode, entry.CityName));
    }

    /// <summary>
    /// HU #11199 — mismas dos condiciones que la resolución por nombre, en el mismo orden: el grant
    /// vigente de la empresa y la entrada del catálogo. <c>GetById</c> solo devuelve organismos
    /// <c>is_active</c>, así que desactivar un OT lo deja fuera aunque el grant siga vivo.
    /// </summary>
    public async Task<ResolvedTransitOffice?> ResolveEnabledByIdAsync(
        Guid tenantId,
        Guid transitOfficeId,
        CancellationToken cancellationToken = default)
    {
        if (transitOfficeId == Guid.Empty)
        {
            return null;
        }

        var enabledIds = await _effectiveList
            .ListEffectiveOfficeIdsAsync(tenantId, cancellationToken)
            .ConfigureAwait(false);

        if (!enabledIds.Contains(transitOfficeId))
        {
            return null;
        }

        var entry = _catalog.GetById(transitOfficeId);
        return entry is null
            ? null
            : new ResolvedTransitOffice(entry.Id, entry.Code, entry.Name, entry.CityCode, entry.CityName);
    }

    /// <summary>
    /// ADR-0084 — mismas dos condiciones (grant vigente de la lista efectiva + entrada activa del catálogo), por el código
    /// del catálogo. Tolera el cero inicial que algunas fuentes pierden (<c>5001000</c> = <c>05001000</c>); nunca inventa un
    /// OT: sin coincidencia exacta tras normalizar, <c>null</c>.
    /// </summary>
    public async Task<ResolvedTransitOffice?> ResolveEnabledByCodeAsync(
        Guid tenantId,
        string transitOfficeCode,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(transitOfficeCode))
        {
            return null;
        }

        var enabledIds = await _effectiveList
            .ListEffectiveOfficeIdsAsync(tenantId, cancellationToken)
            .ConfigureAwait(false);

        var target = NormalizeCode(transitOfficeCode);
        var match = enabledIds
            .Select(_catalog.GetById)
            .FirstOrDefault(o => o is not null && NormalizeCode(o.Code) == target);

        return match is null
            ? null
            : new ResolvedTransitOffice(match.Id, match.Code, match.Name, match.CityCode, match.CityName);
    }

    private static string NormalizeCode(string value)
    {
        var trimmed = value.Trim().TrimStart('0');
        return trimmed.Length == 0 ? "0" : trimmed.ToUpperInvariant();
    }

    /// <summary>
    /// Normaliza un nombre de OT para comparar de forma tolerante: recorta, colapsa espacios internos,
    /// pliega diacríticos españoles (á→a, ñ→n, …) y pasa a mayúsculas invariantes. Así el nombre que
    /// trae el RUNT/Verifik (solo texto, sin DIVIPOLA) casa con el catálogo pese a diferencias de
    /// tildes, mayúsculas o espacios.
    ///
    /// El plegado es MANUAL por code point y NO usa <c>String.Normalize</c>/ICU a propósito: la app
    /// corre con <c>InvariantGlobalization=true</c> (Directory.Build.props), donde
    /// <c>Normalize(FormD)</c> no descompone acentos y cualquier "insensible a tildes" vía ICU queda
    /// mudo. La decodificación UTF-8 del HTTP/BD sí funciona (es codec, no cultura), así que en runtime
    /// el nombre llega con la vocal acentuada real que este plegado convierte.
    /// </summary>
    private static string NormalizeName(string value)
    {
        var collapsed = WhitespaceRegex.Replace(value.Trim(), " ");

        var sb = new StringBuilder(collapsed.Length);
        foreach (var ch in collapsed)
            sb.Append(FoldDiacritic(ch));

        return sb.ToString().ToUpperInvariant();
    }

    /// <summary>
    /// Pliega los diacríticos del español a su vocal/consonante base (mayús. y minús.). Devuelve el
    /// carácter tal cual si no es acentuado. Cubre á/é/í/ó/ú, diéresis (ü), variantes (à/â/ä/ã…) y ñ.
    /// </summary>
    private static char FoldDiacritic(char c) => (int)c switch
    {
        0x00E1 or 0x00E0 or 0x00E4 or 0x00E2 or 0x00E3 => 'a',
        0x00C1 or 0x00C0 or 0x00C4 or 0x00C2 or 0x00C3 => 'A',
        0x00E9 or 0x00E8 or 0x00EB or 0x00EA => 'e',
        0x00C9 or 0x00C8 or 0x00CB or 0x00CA => 'E',
        0x00ED or 0x00EC or 0x00EF or 0x00EE => 'i',
        0x00CD or 0x00CC or 0x00CF or 0x00CE => 'I',
        0x00F3 or 0x00F2 or 0x00F6 or 0x00F4 or 0x00F5 => 'o',
        0x00D3 or 0x00D2 or 0x00D6 or 0x00D4 or 0x00D5 => 'O',
        0x00FA or 0x00F9 or 0x00FC or 0x00FB => 'u',
        0x00DA or 0x00D9 or 0x00DC or 0x00DB => 'U',
        0x00F1 => 'n',
        0x00D1 => 'N',
        _ => c,
    };
}
