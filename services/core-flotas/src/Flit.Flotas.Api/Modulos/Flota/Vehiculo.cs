using Flit.Flotas.Api.Modulos.Comun;

namespace Flit.Flotas.Api.Modulos.Flota;

/// <summary>
/// Un vehículo de la flota de una empresa (ADR-0102: Flotas es dueño del dato). Único por (empresa, placa). Los vencimientos del
/// seguro obligatorio y de la revisión técnico-mecánica los carga la empresa; la verificación automática contra el RUNT llega en
/// la fase F5 por core-consultas.
/// </summary>
public sealed class Vehiculo : IEntidadDeEmpresa
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid TenantId { get; set; }

    /// <summary>Placa normalizada (mayúsculas, sin espacios ni guiones).</summary>
    public string Placa { get; set; } = string.Empty;

    /// <summary>Cómo entró a la flota: <c>manual</c> (placas escritas o archivo) o <c>nit</c> (traído por NIT, fases posteriores).</summary>
    public string Origen { get; set; } = OrigenVehiculo.Manual;

    public DateOnly? SoatVence { get; set; }

    public DateOnly? RtmVence { get; set; }

    /// <summary>Cuándo se cargaron o corrigieron por última vez los vencimientos.</summary>
    public DateTimeOffset? DocumentosAt { get; set; }

    /// <summary>Quién aportó los vencimientos: <c>empresa</c> o <c>plataforma</c> (verificación RUNT, F5).</summary>
    public string? DocumentosOrigen { get; set; }

    public DateTimeOffset CreadoEn { get; set; }

    public Guid CreadoPor { get; set; }
}

public static class OrigenVehiculo
{
    public const string Manual = "manual";
    public const string Nit = "nit";
}

/// <summary>Rastro de lo que hace cada usuario sobre la flota (alta, baja, carga y corrección de vencimientos).</summary>
public sealed class AuditoriaFlota : IEntidadDeEmpresa
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid TenantId { get; set; }

    public Guid UsuarioId { get; set; }

    /// <summary>Código estable: <c>flota.agregada</c>, <c>flota.quitada</c>, <c>flota.vencimientos.cargados</c>, <c>flota.vencimientos.editados</c>.</summary>
    public string Accion { get; set; } = string.Empty;

    /// <summary>JSON con conteos y la placa; nunca datos personales.</summary>
    public string Detalle { get; set; } = "{}";

    public DateTimeOffset Fecha { get; set; }
}
