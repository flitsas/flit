using Flit.Diagnostico.Api.Plataforma;
using Flit.Impuestos.Grpc.V1;
using Flit.Platform.Sdk.Grpc;
using Google.Rpc;
using Grpc.Core;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Flit.Diagnostico.Api.Modulos.Configuracion;

/// <summary>
/// Un contacto de liquidación del impuesto con sus datos (descifrados en core-impuestos). Solo vive en memoria; no se imprime.
/// <see cref="DepartamentoDireccion"/>: código DANE de dos dígitos del departamento de la dirección; <see cref="Celular"/>: hasta 10 dígitos.
/// </summary>
public sealed record ContactoLiquidacionImpuesto(
    Guid Id, string Nombre, bool AplicaTodos, IReadOnlyList<string> Departamentos, string? Direccion, string? Correo, string? Telefono,
    string? DepartamentoDireccion = null, string? Celular = null)
{
    public override string ToString() => $"ContactoLiquidacionImpuesto {{ Id = {Id}, [REDACTADO: PII] }}";
}

/// <summary>Lo que se guarda de un contacto (D8): la entrada del FE de Diagnóstico.</summary>
public sealed record GuardadoContactoImpuesto(
    string Nombre, bool AplicaTodos, IReadOnlyList<string> Departamentos, string? Direccion, string? Correo, string? Telefono,
    string? DepartamentoDireccion = null, string? Celular = null)
{
    public override string ToString() => $"GuardadoContactoImpuesto {{ Nombre = {Nombre}, [REDACTADO: PII] }}";
}

/// <summary>Un departamento habilitado y el contacto que lo cubre (null si ninguno).</summary>
public sealed record DepartamentoCoberturaImpuesto(string Codigo, string Nombre, Guid? ContactoId, string? ContactoNombre);

/// <summary>Cobertura de los contactos por departamento.</summary>
public sealed record CoberturaImpuesto(int Habilitados, int ConContacto, int UsanGeneral, IReadOnlyList<DepartamentoCoberturaImpuesto> Departamentos);

/// <summary>Resultado de <c>ResolverContactoLiquidacion</c> (D5).</summary>
public enum EstadoResolucionContacto
{
    /// <summary>La compañía tiene un contacto para el departamento o el general.</summary>
    Encontrado,

    /// <summary>La compañía no tiene contacto que aplique.</summary>
    SinConfiguracion,

    /// <summary>core-impuestos no respondió, venció el plazo o no está configurado.</summary>
    NoDisponible,
}

/// <summary>
/// El contacto resuelto para un departamento (D5); los datos solo con <see cref="EstadoResolucionContacto.Encontrado"/>.
/// <see cref="DepartamentoNombre"/>: nombre en MAYÚSCULAS del departamento de la dirección del contacto (null si no lo tiene).
/// </summary>
public sealed record ResolucionContactoImpuesto(
    EstadoResolucionContacto Estado, string? Nombre, string? Direccion, string? Correo, string? Telefono, string? Celular = null, string? DepartamentoNombre = null)
{
    public static ResolucionContactoImpuesto SinConfiguracion { get; } = new(EstadoResolucionContacto.SinConfiguracion, null, null, null, null);

    public static ResolucionContactoImpuesto NoDisponible { get; } = new(EstadoResolucionContacto.NoDisponible, null, null, null, null);

    public override string ToString() => $"ResolucionContactoImpuesto {{ Estado = {Estado}, [REDACTADO: PII] }}";
}

/// <summary>
/// Contactos de liquidación del impuesto de una compañía, que viven en core-impuestos (HU #14959, D8=a) y se leen y escriben por
/// <c>flit.impuestos.v1.ImpuestosService</c> con la compañía en <c>x-flit-tenant-id</c>. Las operaciones de administración lanzan
/// <see cref="ReglaException"/> (409 con <see cref="ReglaException.Departamentos"/>, 422, 404 o 503 <see cref="CodigoNoDisponible"/>);
/// <see cref="ResolverAsync"/> nunca lanza: si core-impuestos falla devuelve <see cref="ResolucionContactoImpuesto.NoDisponible"/>.
/// </summary>
/// <example>
/// <code>
/// var r = await cliente.ResolverAsync(empresa, "05", ct); // Encontrado «General», SinConfiguracion o NoDisponible
/// </code>
/// </example>
public interface IClienteContactosImpuesto
{
    public const string CodigoNoDisponible = "IMPUESTOS_NO_DISPONIBLE";

    public const string LiteralNoDisponible = "Los contactos del impuesto no están disponibles en este momento. Intenta de nuevo en unos minutos.";

    Task<IReadOnlyList<ContactoLiquidacionImpuesto>> ListarAsync(Guid empresa, CancellationToken ct);

    Task<CoberturaImpuesto> CoberturaAsync(Guid empresa, CancellationToken ct);

    Task<ContactoLiquidacionImpuesto> GuardarAsync(Guid empresa, Guid? id, GuardadoContactoImpuesto entrada, string? actor, CancellationToken ct);

    Task EliminarAsync(Guid empresa, Guid id, CancellationToken ct);

    Task<ResolucionContactoImpuesto> ResolverAsync(Guid empresa, string departamento, CancellationToken ct);
}

/// <summary>
/// Registro del cliente gRPC de core-impuestos (HU #14959 D5 y D8): con <see cref="ClaveDireccion"/>, token de svc-diagnostico con el
/// scope <see cref="Scope"/> (aud <c>impuestos</c>), plazo <see cref="ClavePlazo"/> (10 s) en la administración y
/// <see cref="ClavePlazoResolucion"/> (2 s) al resolver el contacto de una consulta. El adaptador real se usa si hay cliente registrado
/// (por la dirección, o el doble de una prueba); si no, el «no conectado». TryAdd: las pruebas ponen su doble antes.
/// </summary>
public static class ContactosImpuestoPlataforma
{
    public const string Scope = "platform.impuestos";

    public const string ClaveDireccion = "Diagnostico:Impuestos:Address";

    public const string ClavePlazo = "Diagnostico:Impuestos:PlazoRpcSegundos";

    public const string ClavePlazoResolucion = "Diagnostico:Impuestos:PlazoResolucionSegundos";

    public static IServiceCollection AddContactosImpuesto(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var plazo = TimeSpan.FromSeconds(Math.Clamp(configuration.GetValue(ClavePlazo, 10), 1, 60));
        var plazoResolucion = TimeSpan.FromSeconds(Math.Clamp(configuration.GetValue(ClavePlazoResolucion, 2), 1, 30));
        if (configuration[ClaveDireccion] is { Length: > 0 } direccion)
            services.AddFlitGrpcClient<ImpuestosService.ImpuestosServiceClient>(configuration, new Uri(direccion), Scope, o => o.Deadline = plazo);
        services.TryAddScoped<IClienteContactosImpuesto>(sp =>
            sp.GetService<ImpuestosService.ImpuestosServiceClient>() is { } cliente
                ? new ClienteContactosImpuestoGrpc(cliente, sp.GetRequiredService<TimeProvider>(), plazo, plazoResolucion,
                    sp.GetRequiredService<ILogger<ClienteContactosImpuestoGrpc>>())
                : new ClienteContactosImpuestoNoConectado());
        return services;
    }
}

/// <summary>
/// Adaptador real. Traduce los rechazos de core-impuestos (<c>google.rpc.ErrorInfo</c>, dominio flitsas.com) con literales propios:
/// ALREADY_EXISTS → 409 (con <c>departamentos</c> de la metadata), INVALID_ARGUMENT → 422 (con <c>campo</c>), NOT_FOUND → 404; lo
/// demás → 503 <see cref="IClienteContactosImpuesto.CodigoNoDisponible"/>. Nunca reenvía el mensaje de core-impuestos. Logs: solo el
/// código gRPC.
/// </summary>
internal sealed partial class ClienteContactosImpuestoGrpc(
    ImpuestosService.ImpuestosServiceClient cliente, TimeProvider reloj, TimeSpan plazo, TimeSpan plazoResolucion, ILogger<ClienteContactosImpuestoGrpc> log)
    : IClienteContactosImpuesto
{
    private static readonly Dictionary<string, string> Literales = new(StringComparer.Ordinal)
    {
        ["DEPARTAMENTO_YA_CONFIGURADO"] = "Un departamento elegido ya tiene un contacto configurado.",
        ["CONTACTO_GENERAL_EXISTE"] = "Ya hay un contacto para todos los departamentos.",
        ["CONTACTO_SIN_DATOS"] = "Escribe al menos una dirección, un correo, un teléfono o un celular.",
        ["CONTACTO_SIN_DEPARTAMENTOS"] = "Elige al menos un departamento o marca «Todos los departamentos».",
        ["DEPARTAMENTO_NO_DISPONIBLE"] = "Un departamento elegido no tiene impuesto disponible.",
        ["CORREO_INVALIDO"] = "El correo no es válido.",
        ["TELEFONO_INVALIDO"] = "El teléfono debe tener 7 dígitos.",
        ["CELULAR_INVALIDO"] = "El celular debe tener máximo 10 dígitos.",
        ["VALOR_INVALIDO"] = "Un dato del contacto no es válido.",
        ["CONTACTO_NO_ENCONTRADO"] = "El contacto no existe.",
    };

    public async Task<IReadOnlyList<ContactoLiquidacionImpuesto>> ListarAsync(Guid empresa, CancellationToken ct)
    {
        var r = await LlamarAsync(() => cliente.ListarContactosLiquidacionAsync(new ListarContactosLiquidacionRequest(), Opciones(empresa, plazo, ct)).ResponseAsync).ConfigureAwait(false);
        return [.. r.Contactos.Select(Contacto)];
    }

    public async Task<CoberturaImpuesto> CoberturaAsync(Guid empresa, CancellationToken ct)
    {
        var r = await LlamarAsync(() => cliente.CoberturaContactosLiquidacionAsync(new CoberturaContactosLiquidacionRequest(), Opciones(empresa, plazo, ct)).ResponseAsync).ConfigureAwait(false);
        return new CoberturaImpuesto(r.Habilitados, r.ConContacto, r.UsanGeneral, [.. r.Departamentos.Select(d => new DepartamentoCoberturaImpuesto(
            d.Codigo, d.Nombre, Guid.TryParse(d.ContactoId, out var id) ? id : null, Texto(d.ContactoNombre)))]);
    }

    public async Task<ContactoLiquidacionImpuesto> GuardarAsync(Guid empresa, Guid? id, GuardadoContactoImpuesto entrada, string? actor, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(entrada);
        var pedido = new GuardarContactoLiquidacionRequest
        {
            ContactoId = id?.ToString() ?? string.Empty,
            Nombre = entrada.Nombre,
            AplicaTodos = entrada.AplicaTodos,
            Direccion = entrada.Direccion ?? string.Empty,
            Correo = entrada.Correo ?? string.Empty,
            Telefono = entrada.Telefono ?? string.Empty,
            DepartamentoDireccion = entrada.DepartamentoDireccion ?? string.Empty,
            Celular = entrada.Celular ?? string.Empty,
            Actor = actor ?? string.Empty,
        };
        pedido.Departamentos.AddRange(entrada.Departamentos);
        return Contacto((await LlamarAsync(() => cliente.GuardarContactoLiquidacionAsync(pedido, Opciones(empresa, plazo, ct)).ResponseAsync).ConfigureAwait(false)).Contacto);
    }

    public Task EliminarAsync(Guid empresa, Guid id, CancellationToken ct) =>
        LlamarAsync(() => cliente.EliminarContactoLiquidacionAsync(new EliminarContactoLiquidacionRequest { ContactoId = id.ToString() }, Opciones(empresa, plazo, ct)).ResponseAsync);

    public async Task<ResolucionContactoImpuesto> ResolverAsync(Guid empresa, string departamento, CancellationToken ct)
    {
        try
        {
            var r = (await cliente.ResolverContactoLiquidacionAsync(
                new ResolverContactoLiquidacionRequest { DepartamentoCodigo = departamento }, Opciones(empresa, plazoResolucion, ct)).ResponseAsync.ConfigureAwait(false)).Contacto;
            return r is { Encontrado: true }
                ? new ResolucionContactoImpuesto(EstadoResolucionContacto.Encontrado, Texto(r.Nombre), Texto(r.Direccion), Texto(r.Correo), Texto(r.Telefono),
                    Texto(r.Celular), Texto(r.DepartamentoNombre))
                : ResolucionContactoImpuesto.SinConfiguracion;
        }
        catch (RpcException ex) when (!ct.IsCancellationRequested)
        {
            ResolucionFallida(log, ex.StatusCode);
            return ResolucionContactoImpuesto.NoDisponible;
        }
    }

    private CallOptions Opciones(Guid empresa, TimeSpan limite, CancellationToken ct) =>
        new(new Metadata { { PlatformServiceCallInterceptor.TenantMetadata, empresa.ToString() } }, reloj.GetUtcNow().UtcDateTime.Add(limite), ct);

    private async Task<T> LlamarAsync<T>(Func<Task<T>> llamada)
    {
        try
        {
            return await llamada().ConfigureAwait(false);
        }
        catch (RpcException ex)
        {
            throw Traducir(ex);
        }
    }

    private ReglaException Traducir(RpcException ex)
    {
        var info = ex.GetRpcStatus()?.GetDetail<ErrorInfo>();
        var razon = info is { Domain: PlatformErrorCodes.Domain } && Literales.ContainsKey(info.Reason) ? info.Reason : null;
        switch (ex.StatusCode)
        {
            case StatusCode.AlreadyExists:
                var codigo = razon ?? "DEPARTAMENTO_YA_CONFIGURADO";
                return new ReglaException(codigo, Literales[codigo], StatusCodes.Status409Conflict)
                {
                    Departamentos = info?.Metadata.TryGetValue("departamentos", out var lista) == true
                        ? [.. lista.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(EsDepartamento)]
                        : [],
                };
            case StatusCode.InvalidArgument:
                var invalido = razon ?? "VALOR_INVALIDO";
                return new ReglaException(invalido, Literales[invalido])
                {
                    Campo = info?.Metadata.TryGetValue("campo", out var campo) == true && EsCampo(campo) ? campo : null,
                };
            case StatusCode.NotFound:
                return new ReglaException("CONTACTO_NO_ENCONTRADO", Literales["CONTACTO_NO_ENCONTRADO"], StatusCodes.Status404NotFound);
            default:
                AdministracionFallida(log, ex.StatusCode);
                return new ReglaException(IClienteContactosImpuesto.CodigoNoDisponible, IClienteContactosImpuesto.LiteralNoDisponible, StatusCodes.Status503ServiceUnavailable);
        }
    }

    private static ContactoLiquidacionImpuesto Contacto(ContactoLiquidacionAdministrado c) => new(
        Guid.TryParse(c.Id, out var id) ? id : Guid.Empty, c.Nombre, c.AplicaTodos, [.. c.Departamentos], Texto(c.Direccion), Texto(c.Correo), Texto(c.Telefono),
        Texto(c.DepartamentoDireccion), Texto(c.Celular));

    private static string? Texto(string valor) => string.IsNullOrWhiteSpace(valor) ? null : valor;

    private static bool EsDepartamento(string codigo) => codigo.Length == 2 && codigo.All(char.IsAsciiDigit);

    private static bool EsCampo(string campo) => campo.Length is > 0 and <= 64 && campo.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');

    [LoggerMessage(EventId = 149591, Level = LogLevel.Warning, Message = "ResolverContactoLiquidacion de core-impuestos falló ({Codigo}): el impuesto sigue con el RUNT")]
    private static partial void ResolucionFallida(ILogger logger, StatusCode codigo);

    [LoggerMessage(EventId = 149592, Level = LogLevel.Warning, Message = "La administración de contactos del impuesto en core-impuestos falló ({Codigo})")]
    private static partial void AdministracionFallida(ILogger logger, StatusCode codigo);
}

/// <summary>Sin <see cref="ContactosImpuestoPlataforma.ClaveDireccion"/>: administrar es 503 y resolver es «no disponible».</summary>
internal sealed class ClienteContactosImpuestoNoConectado : IClienteContactosImpuesto
{
    public Task<IReadOnlyList<ContactoLiquidacionImpuesto>> ListarAsync(Guid empresa, CancellationToken ct) => throw NoDisponible();

    public Task<CoberturaImpuesto> CoberturaAsync(Guid empresa, CancellationToken ct) => throw NoDisponible();

    public Task<ContactoLiquidacionImpuesto> GuardarAsync(Guid empresa, Guid? id, GuardadoContactoImpuesto entrada, string? actor, CancellationToken ct) =>
        throw NoDisponible();

    public Task EliminarAsync(Guid empresa, Guid id, CancellationToken ct) => throw NoDisponible();

    public Task<ResolucionContactoImpuesto> ResolverAsync(Guid empresa, string departamento, CancellationToken ct) =>
        Task.FromResult(ResolucionContactoImpuesto.NoDisponible);

    private static ReglaException NoDisponible() =>
        new(IClienteContactosImpuesto.CodigoNoDisponible, IClienteContactosImpuesto.LiteralNoDisponible, StatusCodes.Status503ServiceUnavailable);
}
