using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Flit.Consultas.Grpc.V1;

namespace Flit.Consultas.Api.Comparendos;

internal sealed class ProveedorFcmSimit(IConexionEstadoCuentaFcm conexion, bool habilitado) : IProveedorComparendos
{
    public const string ClaveProveedor = "fcm_simit";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public string Clave => ClaveProveedor;
    public string Nombre => "SIMIT (FCM)";
    public IReadOnlyList<CanalComparendos> Canales => Fuente.Simit;
    public string? NoConectado => habilitado ? conexion.MotivoNoDisponible : ConexionEstadoCuentaFcmNoDisponible.Motivo;

    public async Task<ConsultarComparendosResponse> ConsultarAsync(ConsultarComparendosRequest pedido, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(pedido);
        ct.ThrowIfCancellationRequested();
        var reloj = Stopwatch.StartNew();

        ConsultarComparendosResponse Error(TipoErrorFuente tipo, string mensaje, int? http = null) =>
            Fuente.Error(Clave, tipo, mensaje, http, reloj.ElapsedMilliseconds);

        if (NoConectado is { } motivo)
            return Error(TipoErrorFuente.EstadoNoOk, motivo);

        var porPlaca = pedido.Canal == CanalComparendos.SimitPlaca;
        if (!porPlaca && (pedido.Canal != CanalComparendos.SimitIdentificacion || !string.Equals(pedido.TipoDocumento.Trim(), "NIT", StringComparison.OrdinalIgnoreCase)))
            return Error(TipoErrorFuente.EstadoNoOk, "La consulta por identificación solo admite NIT.");

        var clave = porPlaca ? pedido.Placa.Trim().ToUpperInvariant() : NormalizarNit(pedido.NumeroDocumento);
        var valida = porPlaca ? clave.Length is >= 4 and <= 8 && clave.All(char.IsAsciiLetterOrDigit)
            : clave.Length is >= 6 and <= 13 && clave.All(char.IsAsciiDigit);
        if (!valida)
            return Error(TipoErrorFuente.EstadoNoOk, porPlaca ? "La placa no es válida." : "El NIT no es válido.");

        ResultadoConexionFcm resultado;
        try
        {
            resultado = await conexion.ConsultarAsync(new(pedido.Canal, clave), ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return Error(TipoErrorFuente.Timeout, "La consulta superó el tiempo de espera.");
        }
        catch (TimeoutException)
        {
            return Error(TipoErrorFuente.Timeout, "La consulta superó el tiempo de espera.");
        }
        catch (HttpRequestException)
        {
            return Error(TipoErrorFuente.Red, "La fuente no está disponible.");
        }

        if (resultado.TipoError != TipoErrorFuente.Unspecified)
            return Error(resultado.TipoError, "La fuente no pudo completar la consulta.", resultado.HttpStatus);
        if (resultado.HttpStatus is < 200 or >= 300)
            return Error(TipoErrorFuente.HttpNoExitoso, "La fuente no pudo completar la consulta.", resultado.HttpStatus);

        try
        {
            var cuenta = resultado.Cuerpo is null ? null : JsonSerializer.Deserialize<EstadoCuenta>(resultado.Cuerpo, Json);
            // La marca de paz y salvo corresponde a personas. Para placa se verifica el tipo de consulta y la lista.
            if (cuenta?.Multas is not { } multas || cuenta.Error == true || cuenta.ParamEntradaPlaca != porPlaca
                || multas.Any(m => !NumeroValido(m?.NumeroComparendo)
                    || (porPlaca && Texto(m?.Placa) is { } placa && !string.Equals(placa, clave, StringComparison.OrdinalIgnoreCase))))
                return Error(TipoErrorFuente.RespuestaInvalida, "La respuesta de la fuente está incompleta o no es válida.", resultado.HttpStatus);

            var parcial = new ResultadoParcialFuente { Resultado = multas.Count == 0 ? ResultadoFuente.ExitosaVacia : ResultadoFuente.ExitosaConDatos };
            parcial.Comparendos.AddRange(multas.Select(Mapear));
            var respuesta = new ConsultarComparendosResponse { Proveedor = Clave, DuracionMs = (int)Math.Min(reloj.ElapsedMilliseconds, int.MaxValue), Parciales = { parcial } };
            if (resultado.HttpStatus is { } status)
                respuesta.HttpStatus = status;
            return respuesta;
        }
        catch (JsonException)
        {
            return Error(TipoErrorFuente.RespuestaInvalida, "La respuesta de la fuente está incompleta o no es válida.", resultado.HttpStatus);
        }
    }

    private static string NormalizarNit(string valor)
    {
        var nit = valor.Trim();
        // La agenda ya manda los dígitos concatenados. También se acepta el guion que distingue el DV.
        return nit.Length is >= 8 and <= 14 && nit[^2] == '-' ? nit.Remove(nit.Length - 2, 1) : nit;
    }

    private static bool NumeroValido(string? numero)
    {
        // Validar antes de reconciliar: un número descartado no puede convertirse en una ausencia.
        var texto = numero?.Trim();
        return texto is { Length: > 0 and <= 40 } && texto.Any(char.IsAsciiDigit);
    }

    private static ComparendoDeFuente Mapear(Multa multa)
    {
        var c = new ComparendoDeFuente { Numero = multa.NumeroComparendo!.Trim() };
        if (Texto(multa.Placa) is { } placa) c.Placa = placa.ToUpperInvariant();
        if (Texto(multa.OrganismoTransito) is { } secretaria) c.Secretaria = secretaria;
        if (multa.Infracciones?.FirstOrDefault() is { } infraccion)
        {
            if (Texto(infraccion.CodigoInfraccion) is { } codigo) c.CodigoInfraccion = codigo;
            if (Texto(infraccion.DescripcionInfraccion) is { } descripcion) c.DescripcionInfraccion = descripcion;
        }

        if (Fecha(multa.FechaComparendo) is { } imposicion) c.FechaImposicion = imposicion;
        if (Fecha(multa.FechaNotificacion) is { } notificacion) c.FechaNotificacion = notificacion;
        if (Fecha(multa.FechaResolucion) is { } fechaResolucion) c.FechaResolucion = fechaResolucion;
        if (Fecha(multa.FechaCoactivo) is { } fechaCoactivo) c.FechaCoactivo = fechaCoactivo;
        if (multa.Valor is { } capital) c.ValorCapital = Fuente.Pesos(capital);
        if ((multa.ValorPagar ?? multa.Valor) is { } total) c.ValorTotal = Fuente.Pesos(total);
        if (Texto(multa.EstadoComparendo) is { } estado) c.EstadoFuente = estado;
        if (Texto(multa.EstadoCartera) is { } cartera) c.EstadoCartera = cartera;
        if (multa.IdEstadoCartera is { } codigoCartera) c.EstadoCarteraCodigo = codigoCartera.ToString(CultureInfo.InvariantCulture);
        if (Texto(multa.NumeroResolucion) is { } resolucion) c.NumeroResolucion = resolucion;
        if (Texto(multa.NroCoactivo) is { } coactivo) c.NumeroCoactivo = coactivo;
        if (Texto(multa.EstadoPago) is { } pago) c.EstadoPago = pago;
        if (Texto(multa.ReferenciaPago) is { } referencia) c.ReferenciaPago = referencia;
        if (multa.Impreso is { } impreso) c.LiquidacionImpresa = impreso;
        Fuente.MarcarCamara(c, multa.ComparendoElectronico);
        if (Fuente.SiNo(multa.PoseeCurso) is { } curso) c.PoseeCurso = curso;
        return c;
    }

    private static string? Texto(string? valor) => string.IsNullOrWhiteSpace(valor) ? null : valor.Trim();

    private static string? Fecha(string? valor) =>
        Fuente.Fecha(valor) is { } fecha && string.CompareOrdinal(fecha, "1950-01-01") > 0 ? fecha : null;

    private sealed record EstadoCuenta(List<Multa>? Multas, bool? ParamEntradaPlaca, bool? Error);

    private sealed record Multa(string? NumeroComparendo, string? Placa, string? OrganismoTransito, List<Infraccion>? Infracciones, string? FechaComparendo,
        string? FechaNotificacion, string? FechaResolucion, string? FechaCoactivo, decimal? Valor, decimal? ValorPagar, string? EstadoComparendo,
        string? EstadoCartera, int? IdEstadoCartera, string? NumeroResolucion, string? NroCoactivo, string? EstadoPago, string? ReferenciaPago,
        bool? Impreso, string? PoseeCurso, bool? ComparendoElectronico);

    private sealed record Infraccion(string? CodigoInfraccion, string? DescripcionInfraccion);
}
