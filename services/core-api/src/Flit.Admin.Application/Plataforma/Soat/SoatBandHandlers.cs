using System.Text.Json;
using System.Text.RegularExpressions;
using Flit.Admin.Application.Plataforma.MontosAnuales;
using Flit.Admin.Domain.Plataforma.Soat;

namespace Flit.Admin.Application.Plataforma.Soat;

public sealed class ListSoatBandsHandler(ISoatTariffRepository repository)
{
    public async Task<SoatBandListResponse> HandleAsync(CancellationToken cancellationToken = default)
    {
        var bands = await repository.ListBandsAsync(cancellationToken).ConfigureAwait(false);
        return new SoatBandListResponse(bands.Select(ToResponse).ToList());
    }

    internal static SoatBandResponse ToResponse(SoatBandItem b) =>
        new(b.Id, b.Code, b.Name, b.MinCc, b.MaxCc, b.IsActive, b.RowVersion, b.UpdatedAt, b.HasTariffs);
}

public sealed class CreateSoatBandHandler(ISoatTariffRepository repository)
{
    public async Task<(SoatBandResponse? Band, MontosAnualesError? Error)> HandleAsync(
        CreateSoatBandRequest request,
        Guid actorId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.Code is not { } code || !SoatBandRules.CodePattern().IsMatch(code))
            return (null, MontosAnualesError.Invalido(SoatTariffErrors.CodigoInvalido));
        if (SoatBandRules.Validate(request.Name, request.MinCc, request.MaxCc, out var name, out var min, out var max) is { } error)
            return (null, MontosAnualesError.Invalido(error));

        try
        {
            var created = await repository.CreateBandAsync(code, name, min, max, actorId, cancellationToken).ConfigureAwait(false);
            return (ListSoatBandsHandler.ToResponse(created), null);
        }
        catch (SoatBandDuplicateException)
        {
            return (null, new MontosAnualesError(SoatTariffErrors.TramoDuplicado, MontosAnualesFallo.Conflicto));
        }
        catch (SoatBandOverlapException)
        {
            return (null, MontosAnualesError.Invalido(SoatTariffErrors.TramoTraslapado));
        }
    }
}

public sealed class UpdateSoatBandHandler(ISoatTariffRepository repository)
{
    public async Task<(SoatBandResponse? Band, MontosAnualesError? Error)> HandleAsync(
        Guid id,
        UpdateSoatBandRequest request,
        Guid actorId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (SoatBandRules.Validate(request.Name, request.MinCc, request.MaxCc, out var name, out var min, out var max) is { } error)
            return (null, MontosAnualesError.Invalido(error));
        if (request.IsActive is not { } isActive)
            return (null, MontosAnualesError.Invalido(SoatTariffErrors.EstadoObligatorio));

        try
        {
            var updated = await repository
                .UpdateBandAsync(id, new SoatBandUpdate(name, min, max, isActive, request.RowVersion), actorId, cancellationToken)
                .ConfigureAwait(false);
            return (ListSoatBandsHandler.ToResponse(updated), null);
        }
        catch (SoatBandNotFoundException)
        {
            return (null, MontosAnualesError.NoEncontrado(SoatTariffErrors.TramoNoEncontrado));
        }
        catch (SoatBandConcurrencyException)
        {
            return (null, MontosAnualesError.Conflicto());
        }
        catch (SoatBandHasTariffsException)
        {
            return (null, MontosAnualesError.Invalido(SoatTariffErrors.TramoConTarifas));
        }
        catch (SoatBandOverlapException)
        {
            return (null, MontosAnualesError.Invalido(SoatTariffErrors.TramoTraslapado));
        }
    }
}

internal static partial class SoatBandRules
{
    private const int MaxCilindraje = 99_999;
    private const int MaxNombre = 80;

    /// <summary><c>\z</c> y no <c>$</c>, que admite un salto de línea al final (SF-16).</summary>
    [GeneratedRegex(@"\A[A-Z0-9_]{1,40}\z")]
    public static partial Regex CodePattern();

    public static string? Validate(
        string? rawName, JsonElement rawMin, JsonElement rawMax, out string name, out int min, out int? max)
    {
        (name, min, max) = ((rawName ?? string.Empty).Trim(), 0, null);
        if (name.Length == 0)
            return SoatTariffErrors.NombreObligatorio;
        if (name.Length > MaxNombre || name.Any(char.IsControl))
            return SoatTariffErrors.NombreInvalido;
        if (!MontosAnualesReglas.TryEnteroONull(rawMin, 0, MaxCilindraje, out var desde) || desde is null
            || !MontosAnualesReglas.TryEnteroONull(rawMax, desde.Value, MaxCilindraje, out var hasta))
            return SoatTariffErrors.RangoInvalido;

        (min, max) = ((int)desde.Value, (int?)hasta);
        return null;
    }
}
