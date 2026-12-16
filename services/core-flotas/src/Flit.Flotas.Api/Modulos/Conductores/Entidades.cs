using Flit.Flotas.Api.Modulos.Comun;

namespace Flit.Flotas.Api.Modulos.Conductores;

public static class Categorias
{
    public static readonly string[] Licencia = ["A1", "A2", "B1", "B2", "B3", "C1", "C2", "C3"];
}

/// <summary>
/// Conductor identificado por el código interno que le da la empresa (por ejemplo «C-014»): no se guardan nombres ni documentos, la
/// empresa sabe en su propio sistema quién es. Se guardan la categoría y el vencimiento de la licencia.
/// </summary>
public sealed class Conductor : IEntidadDeEmpresa
{
    public Guid TenantId { get; set; }

    public string Codigo { get; set; } = string.Empty;

    public string? Categoria { get; set; }

    public DateOnly? LicenciaVence { get; set; }

    public DateTimeOffset CreadoEn { get; set; }

    public DateTimeOffset ActualizadoEn { get; set; }
}

/// <summary>Qué vehículo tuvo cada conductor y en qué fechas. Sin fecha de fin, sigue asignado.</summary>
public sealed class Asignacion : IEntidadDeEmpresa
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid TenantId { get; set; }

    public string Placa { get; set; } = string.Empty;

    public string Conductor { get; set; } = string.Empty;

    public DateOnly Desde { get; set; }

    public DateOnly? Hasta { get; set; }

    public DateTimeOffset CreadoEn { get; set; }

    public bool VigenteEl(DateOnly dia) => Desde <= dia && (Hasta is null || dia <= Hasta);
}
