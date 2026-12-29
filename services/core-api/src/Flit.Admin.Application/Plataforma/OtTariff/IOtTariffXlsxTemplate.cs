namespace Flit.Admin.Application.Plataforma.OtTariff;

public sealed record OtTariffTemplateFile(byte[] Content, string Mimetype, string Filename);

/// <summary>Genera la plantilla vacía de 21 columnas (HU #15293).</summary>
public interface IOtTariffXlsxTemplate
{
    OtTariffTemplateFile Build();
}
