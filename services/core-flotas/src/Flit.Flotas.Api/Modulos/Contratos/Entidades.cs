using Flit.Flotas.Api.Modulos.Comun;

namespace Flit.Flotas.Api.Modulos.Contratos;

/// <summary>
/// En qué fechas una placa estuvo entregada bajo un contrato de la empresa (leasing, renting, arrendamiento). Con eso cada
/// comparendo se atribuye al contrato vigente el día de la infracción. No se guardan nombres ni documentos del cliente: solo la
/// referencia con que la empresa identifica el contrato.
/// </summary>
public sealed class Contrato : IEntidadDeEmpresa
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid TenantId { get; set; }

    public string Placa { get; set; } = string.Empty;

    public string Referencia { get; set; } = string.Empty;

    public DateOnly Desde { get; set; }

    public DateOnly? Hasta { get; set; }

    public DateTimeOffset CreadoEn { get; set; }

    public DateTimeOffset ActualizadoEn { get; set; }

    public bool VigenteEl(DateOnly dia) => Desde <= dia && (Hasta is null || dia <= Hasta);
}

/// <summary>En qué va el cobro de un comparendo al cliente del contrato. Sin fila, está por cobrar.</summary>
public sealed class Recobro : IEntidadDeEmpresa
{
    public Guid TenantId { get; set; }

    /// <summary>Número del comparendo (lo conoce Comparendos; Flotas solo lo referencia).</summary>
    public string Numero { get; set; } = string.Empty;

    public string Estado { get; set; } = EstadosRecobro.Cobrado;

    public string? Nota { get; set; }

    public DateTimeOffset ActualizadoEn { get; set; }

    public Guid ActualizadoPor { get; set; }
}

public static class EstadosRecobro
{
    public const string PorCobrar = "por_cobrar";
    public const string Cobrado = "cobrado";
    public const string Recuperado = "recuperado";
    public const string NoAplica = "no_aplica";
    public const string SinContrato = "sin_contrato";

    public static readonly string[] Todos = [PorCobrar, Cobrado, Recuperado, NoAplica];

    /// <summary>A qué estado puede pasar cada uno (la misma regla en pantalla y en el servidor).</summary>
    private static readonly Dictionary<string, string[]> Pasos = new(StringComparer.Ordinal)
    {
        [PorCobrar] = [NoAplica, Cobrado],
        [Cobrado] = [PorCobrar, Recuperado],
        [Recuperado] = [Cobrado],
        [NoAplica] = [PorCobrar],
    };

    /// <summary>Estados desde los que se puede llegar a <paramref name="destino"/>.</summary>
    public static IReadOnlyList<string> OrigenesDe(string destino) => [.. Todos.Where(e => Pasos[e].Contains(destino, StringComparer.Ordinal))];
}
