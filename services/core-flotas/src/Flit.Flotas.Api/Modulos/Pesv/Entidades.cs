using Flit.Flotas.Api.Modulos.Comun;

namespace Flit.Flotas.Api.Modulos.Pesv;

/// <summary>Configuración del PESV de la organización. Nulo en <see cref="Vehiculos"/>: cuentan los de la flota en el inventario.</summary>
public sealed class PesvConfig : IEntidadDeEmpresa
{
    public Guid TenantId { get; set; }

    public int Misionalidad { get; set; } = 2;

    public int Conductores { get; set; }

    public int Colaboradores { get; set; }

    public int Contratistas { get; set; }

    public int? Vehiculos { get; set; }

    /// <summary>Los responsables van por cargo, nunca por nombre: el PESV se opera por roles.</summary>
    public string? CargoLider { get; set; }

    public DateTimeOffset ActualizadoEn { get; set; }

    public Guid ActualizadoPor { get; set; }
}

public sealed class PesvPaso : IEntidadDeEmpresa
{
    public Guid TenantId { get; set; }

    public int Anio { get; set; }

    public int Paso { get; set; }

    public string Estado { get; set; } = "pendiente";

    public string? Evidencia { get; set; }

    public string? Responsable { get; set; }

    public DateOnly? Revisado { get; set; }

    public DateTimeOffset ActualizadoEn { get; set; }

    public Guid ActualizadoPor { get; set; }
}

public sealed class PesvMeta : IEntidadDeEmpresa
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid TenantId { get; set; }

    public int Anio { get; set; }

    public string Descripcion { get; set; } = string.Empty;

    public int? Indicador { get; set; }

    public bool? Alcanzada { get; set; }

    public DateTimeOffset CreadoEn { get; set; }
}

public sealed class PesvActividad : IEntidadDeEmpresa
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid TenantId { get; set; }

    public int Anio { get; set; }

    public int? Paso { get; set; }

    public string Tipo { get; set; } = "general";

    public string Descripcion { get; set; } = string.Empty;

    public string? Responsable { get; set; }

    public DateOnly Programada { get; set; }

    public DateOnly? Ejecutada { get; set; }

    public DateTimeOffset CreadoEn { get; set; }
}

/// <summary>Medición manual de un indicador que el sistema no calcula. Periodo: <c>A</c> (año), <c>T1</c>..<c>T4</c> o <c>M01</c>..<c>M12</c>.</summary>
public sealed class PesvMedicion : IEntidadDeEmpresa
{
    public Guid TenantId { get; set; }

    public int Anio { get; set; }

    public int Indicador { get; set; }

    public string Periodo { get; set; } = "A";

    public decimal Numerador { get; set; }

    public decimal? Denominador { get; set; }

    public string? Nota { get; set; }

    public DateTimeOffset ActualizadoEn { get; set; }

    public Guid ActualizadoPor { get; set; }
}

public sealed class PesvHallazgo : IEntidadDeEmpresa
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid TenantId { get; set; }

    public int Anio { get; set; }

    public string Origen { get; set; } = "otro";

    public string Descripcion { get; set; } = string.Empty;

    public string? Accion { get; set; }

    public string? Responsable { get; set; }

    public DateOnly? Vence { get; set; }

    public DateOnly? Cerrado { get; set; }

    public DateTimeOffset CreadoEn { get; set; }
}
