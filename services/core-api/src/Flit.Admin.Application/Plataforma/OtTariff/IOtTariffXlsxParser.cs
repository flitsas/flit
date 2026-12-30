using Flit.Admin.Domain.Plataforma.OtTariff;

namespace Flit.Admin.Application.Plataforma.OtTariff;

/// <summary>Lee la plantilla xlsx de 21 columnas con DocumentFormat.OpenXml (HU #15293).</summary>
public interface IOtTariffXlsxParser
{
    OtTariffParseResult Parse(Stream xlsx, CancellationToken cancellationToken = default);
}
