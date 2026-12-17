using Flit.Flotas.Api.Modulos.Comun;

namespace Flit.Flotas.Api.Modulos.Activos;

public static class EstadosActivo
{
    public const string Activo = "activo";
    public const string PorAclarar = "por_aclarar";
    public const string Vendido = "vendido";
    public const string Traspasado = "traspasado";
    public const string Baja = "baja";

    public static readonly string[] Todos = [Activo, PorAclarar, Vendido, Traspasado, Baja];

    /// <summary>Estados con los que el vehículo ya no es de la empresa: no se le calcula riesgo de documentos.</summary>
    public static readonly string[] FueraDelInventario = [Vendido, Traspasado, Baja];
}

public static class TiposSiniestro
{
    public static readonly string[] Todos = ["solo_danos", "heridos_leves", "heridos_graves", "fatalidad", "hurto", "otro"];

    /// <summary>Los que cuentan como «siniestro grave» en el riesgo del activo.</summary>
    public static readonly string[] Graves = ["heridos_graves", "fatalidad", "hurto"];
}

public static class Reclamos
{
    public static readonly string[] Todos = ["sin_reclamo", "en_tramite", "pagado", "negado"];
}

public static class OrigenesSiniestro
{
    public static readonly string[] Todos = ["locatario", "aseguradora", "empresa"];
}

public static class TiposMantenimiento
{
    public static readonly string[] Todos = ["preventivo", "correctivo"];
}

/// <summary>
/// Siniestro declarado por el locatario, la aseguradora o la empresa. Los niveles siguen la pirámide del PESV (Res. 40595 de 2022).
/// Por regla del proyecto no se guardan personas: se cuentan heridos y fallecidos, y el conductor, si se sabe, va por su código interno.
/// </summary>
public sealed class Siniestro : IEntidadDeEmpresa
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid TenantId { get; set; }

    public string Placa { get; set; } = string.Empty;

    public DateOnly Ocurrido { get; set; }

    public string? Municipio { get; set; }

    public string Tipo { get; set; } = string.Empty;

    public int Heridos { get; set; }

    public int Fallecidos { get; set; }

    /// <summary>Si iba en un desplazamiento laboral del locatario; puede no saberse.</summary>
    public bool? Laboral { get; set; }

    public string? Conductor { get; set; }

    public decimal? CostoDirecto { get; set; }

    public decimal? CostoIndirecto { get; set; }

    public decimal? Indemnizado { get; set; }

    public string Reclamo { get; set; } = "sin_reclamo";

    public string Origen { get; set; } = string.Empty;

    public string? Nota { get; set; }

    public DateTimeOffset CreadoEn { get; set; }

    public Guid CreadoPor { get; set; }

    public DateTimeOffset ActualizadoEn { get; set; }
}

/// <summary>Mantenimiento hecho por el taller o el locatario: alimenta la hoja de vida del vehículo.</summary>
public sealed class Mantenimiento : IEntidadDeEmpresa
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid TenantId { get; set; }

    public string Placa { get; set; } = string.Empty;

    public DateOnly Fecha { get; set; }

    public int? Kilometraje { get; set; }

    public string Tipo { get; set; } = string.Empty;

    /// <summary>Vacío si no hay descripción (así el mismo mantenimiento cargado dos veces no se duplica).</summary>
    public string Descripcion { get; set; } = string.Empty;

    public string? Taller { get; set; }

    public decimal? Costo { get; set; }

    /// <summary><c>empresa</c> (a mano), <c>archivo</c> o <c>api</c>.</summary>
    public string Origen { get; set; } = "empresa";

    public DateTimeOffset CreadoEn { get; set; }

    public Guid CreadoPor { get; set; }
}

/// <summary>Lectura del odómetro: una por vehículo y día. El odómetro no retrocede.</summary>
public sealed class LecturaOdometro : IEntidadDeEmpresa
{
    public Guid TenantId { get; set; }

    public string Placa { get; set; } = string.Empty;

    public DateOnly Leido { get; set; }

    public int Kilometraje { get; set; }

    /// <summary><c>empresa</c>, <c>archivo</c>, <c>mantenimiento</c> o <c>api</c>.</summary>
    public string Origen { get; set; } = "empresa";

    public DateTimeOffset CreadoEn { get; set; }
}
