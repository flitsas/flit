using System.Globalization;
using Flit.Consultas.Grpc.V1;
using Grpc.Core;
using Microsoft.Extensions.Caching.Memory;

namespace Flit.Flotas.Api.Modulos.Verificacion;

/// <summary>Datos técnicos no-PII extraídos en la misma sesión de consulta RUNT (sin propietarios ni documentos personales).</summary>
public sealed record DatosTecnicosRunt(
    string? Marca,
    string? Linea,
    string? Vin,
    string? Modelo,
    string? ClaseVehiculo,
    string? TipoServicio,
    string? Cilindraje,
    string? Combustible,
    string? OrganismoTransito,
    DateOnly? FechaMatricula,
    string? NoChasis = null,
    string? Color = null,
    string? Prendas = null,
    string? TieneGravamenes = null,
    string? Blindado = null,
    string? NivelBlindaje = null,
    string? EstadoVehiculo = null);

/// <summary>Resultado de verificar una placa en el RUNT: fechas, datos técnicos no-PII y NITs jurídicos propietarios (nunca cédulas ni nombres — Ley 1581).</summary>
public sealed record DocumentosRunt(
    string Resultado,
    DateOnly? SoatVence,
    DateOnly? RtmVence,
    DatosTecnicosRunt? Tecnicos = null,
    IReadOnlyList<string>? NitsPropietarios = null);

public static class ResultadosVerificacion
{
    /// <summary>El RUNT devolvió el vehículo con al menos una de las dos fechas.</summary>
    public const string Ok = "ok";

    /// <summary>El RUNT no registra el vehículo o no trae ninguna de las dos fechas.</summary>
    public const string SinDatos = "sin_datos";

    /// <summary>El proveedor falló o no está disponible: no se cambia nada y se puede reintentar.</summary>
    public const string Error = "error";
}

/// <summary>
/// Verificación de SOAT y técnico-mecánica de una placa en el RUNT por core-consultas (ADR-0065). Flotas no guarda lo que el RUNT dice del
/// propietario (Ley 1581): el adaptador devuelve solo las fechas y no registra placas ni documentos en los logs.
/// </summary>
public interface IFuenteRunt
{
    /// <summary>False si no hay conexión configurada con core-consultas en este ambiente.</summary>
    bool Disponible { get; }

    Task<DocumentosRunt> ConsultarAsync(string placa, CancellationToken ct);
}

internal sealed class SinRunt : IFuenteRunt
{
    public bool Disponible => false;

    public Task<DocumentosRunt> ConsultarAsync(string placa, CancellationToken ct) =>
        Task.FromResult(new DocumentosRunt(ResultadosVerificacion.Error, null, null));
}

/// <summary>Adaptador gRPC de <c>RuntIntempoService.ConsultarPorPlaca</c>. Token de servicio con scope <c>platform.consultas</c> y empresa en la metadata.</summary>
internal sealed partial class FuenteRuntIntempo(RuntIntempoService.RuntIntempoServiceClient cliente, ILogger<FuenteRuntIntempo> log, IMemoryCache? cache = null) : IFuenteRunt
{
    public const string Scope = "platform.consultas";
    public const string ClaveDireccion = "Flotas:Consultas:Address";
    public const string ClaveDeadline = "Flotas:Consultas:DeadlineSegundos";
    public const int DeadlinePorDefectoSegundos = 60;
    internal static readonly TimeSpan VigenciaSesionRunt = TimeSpan.FromMinutes(15);

    public bool Disponible => true;

    public async Task<DocumentosRunt> ConsultarAsync(string placa, CancellationToken ct)
    {
        try
        {
            if (cache is not null && cache.TryGetValue(("runt:intempo:raw", placa), out ConsultarVehiculoIntempoResponse? enSesion) && enSesion is not null)
                return Mapear(enSesion);
            var r = await cliente.ConsultarPorPlacaAsync(new ConsultarPorPlacaRequest { Placa = placa }, cancellationToken: ct).ConfigureAwait(false);
            if (cache is not null && r.Resultado == ResultadoRuntIntempo.Encontrado)
                cache.Set(("runt:intempo:raw", placa), r, VigenciaSesionRunt);
            return Mapear(r);
        }
        catch (RpcException ex) when (!ct.IsCancellationRequested)
        {
            // Solo el código gRPC: ni la placa ni el detalle del proveedor.
            Fallo(log, ex.StatusCode);
            return new DocumentosRunt(ResultadosVerificacion.Error, null, null);
        }
    }

    /// <summary>De la respuesta tipada a las dos fechas; el resto del mensaje (propietarios, garantías) se descarta aquí mismo.</summary>
    internal static DocumentosRunt Mapear(ConsultarVehiculoIntempoResponse r) => r.Resultado switch
    {
        ResultadoRuntIntempo.Encontrado => Fechas(r.Vehiculo),
        ResultadoRuntIntempo.NoEncontrado => new DocumentosRunt(ResultadosVerificacion.SinDatos, null, null),
        _ => new DocumentosRunt(ResultadosVerificacion.Error, null, null),
    };

    private static DocumentosRunt Fechas(VehiculoIntempo? v)
    {
        // El SOAT que cuenta es el de vencimiento más lejano; de la revisión, la fecha de vigencia más lejana.
        var soat = v?.Soat.Select(s => FechaRunt(s.FechaVencimiento)).Where(f => f is not null).Max();
        var rtm = v?.TecnoMecanica.Select(t => FechaRunt(t.FechaVigente)).Where(f => f is not null).Max();
        var ig = v?.InformacionGeneral;
        DatosTecnicosRunt? tecnicos = ig is null ? null : new DatosTecnicosRunt(
            Texto(ig.Marca),
            Texto(ig.Linea),
            Texto(ig.NoVin) ?? Texto(v?.Vin),
            Texto(ig.Modelo),
            Texto(ig.ClaseVehiculo),
            Texto(ig.TipoServicio),
            Texto(ig.Cilidraje),
            Texto(ig.TipoCombustible),
            Texto(ig.OrganismoTransito),
            FechaRunt(ig.FechaMatricula),
            Texto(ig.NoChasis),
            Texto(ig.Color),
            Texto(ig.Prendas),
            Texto(ig.TieneGravamenes),
            Texto(v?.InformacionBlindaje?.Blindado),
            Texto(v?.InformacionBlindaje?.NivelBlindaje),
            Texto(ig.EstadoDelVehiculo));
        var nits = ExtraerNitsJuridicos(v);
        return soat is null && rtm is null && tecnicos is null
            ? new DocumentosRunt(ResultadosVerificacion.SinDatos, null, null)
            : new DocumentosRunt(ResultadosVerificacion.Ok, soat, rtm, tecnicos, nits);
    }

    /// <summary>
    /// Extrae únicamente números de NIT empresarial (tipo N / NIT) para validar propiedad contra los NITs configurados
    /// de la compañía. Jamás lee ni conserva cédulas o nombres de personas naturales (Ley 1581).
    /// </summary>
    private static IReadOnlyList<string>? ExtraerNitsJuridicos(VehiculoIntempo? v)
    {
        if (v is null) return null;
        var lista = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in v.PropietariosActuales)
        {
            var esNit = string.Equals(p.IdTipoDocumento?.Trim(), "N", StringComparison.OrdinalIgnoreCase)
                || (p.TipoDocumento?.Contains("NIT", StringComparison.OrdinalIgnoreCase) ?? false);
            if (!esNit) continue;
            var digitos = new string((p.NoDocumento ?? string.Empty).Where(char.IsAsciiDigit).ToArray());
            if (digitos.Length is >= 6 and <= 15) lista.Add(digitos);
        }

        foreach (var o in v.Owner)
        {
            var esNit = string.Equals(o.DocumentType?.Trim(), "N", StringComparison.OrdinalIgnoreCase)
                || (o.DocumentType?.Contains("NIT", StringComparison.OrdinalIgnoreCase) ?? false);
            if (!esNit) continue;
            var digitos = new string((o.DocumentNumber ?? string.Empty).Where(char.IsAsciiDigit).ToArray());
            if (digitos.Length is >= 6 and <= 15) lista.Add(digitos);
        }

        return lista.Count > 0 ? lista.ToList() : null;
    }

    private static string? Texto(string? valor) => string.IsNullOrWhiteSpace(valor) ? null : valor.Trim();

    /// <summary>Fecha del RUNT, <c>dd/MM/yyyy</c> (también acepta <c>yyyy-MM-dd</c>); null si no es una fecha.</summary>
    internal static DateOnly? FechaRunt(string? texto) =>
        DateOnly.TryParseExact(texto?.Trim(), ["dd/MM/yyyy", "d/M/yyyy", "yyyy-MM-dd"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var f) && f.Year is >= 2000 and <= 2100 ? f : null;

    [LoggerMessage(EventId = 138001, Level = LogLevel.Warning, Message = "core-consultas respondió {Codigo} a la verificación RUNT")]
    private static partial void Fallo(ILogger logger, StatusCode codigo);
}
