using Flit.Identidad.Grpc.V1;

namespace Flit.Iruc.Api.Habilitaciones;

/// <summary>Una compañía que puede tener IRUC encendido, tal como la tiene Identidad.</summary>
public sealed record CompaniaIruc(Guid Id, string Nombre);

/// <summary>
/// Las compañías con IRUC encendido, para el selector de «Habilitar servicio a un cliente». Sale de Identidad (no de
/// core-api): el token de IRUC no lo acepta core-api (su audiencia es <c>iruc</c>). Devuelve null si Identidad no está
/// configurada; si no responde, la llamada lanza y el endpoint responde 503 (nunca una lista vacía).
/// </summary>
public interface ICompaniasPlataforma
{
    Task<IReadOnlyList<CompaniaIruc>?> ListarAsync(CancellationToken ct);
}

/// <summary>Por <c>flit.identidad.v1.EmpresasService.ListarEmpresasConProducto</c> con el producto <c>iruc</c> (scope <c>platform.identidad.empresas</c>).</summary>
internal sealed class CompaniasPlataformaIdentidad(EmpresasService.EmpresasServiceClient cliente) : ICompaniasPlataforma
{
    /// <summary>Scope con el que core-iruc pide la lista a Identidad (lo declara svc-iruc en Suite:Oidc:ServiceClients).</summary>
    public const string Scope = "platform.identidad.empresas";

    /// <summary>Dirección gRPC de core-identity (<c>Iruc__Identidad__Address</c>). Vacía = no hay lista.</summary>
    public const string ClaveAddress = "Iruc:Identidad:Address";

    /// <summary>Código del producto IRUC en la plataforma (igual que <c>ProductCodes.Iruc</c> de core-api).</summary>
    internal const string Producto = "iruc";

    public async Task<IReadOnlyList<CompaniaIruc>?> ListarAsync(CancellationToken ct)
    {
        var r = await cliente.ListarEmpresasConProductoAsync(
            new ListarEmpresasConProductoRequest { Producto = Producto }, cancellationToken: ct).ConfigureAwait(false);
        return Mapear(r.Empresas);
    }

    /// <summary>Descarta los ids que no son un uuid, repite una compañía una sola vez y ordena por nombre.</summary>
    internal static IReadOnlyList<CompaniaIruc> Mapear(IEnumerable<Empresa> empresas) =>
        [.. empresas
            .Select(e => (Valido: Guid.TryParse(e.Id, out var id) && id != Guid.Empty, Id: id, Nombre: e.Nombre.Trim()))
            .Where(x => x.Valido && x.Nombre.Length > 0)
            .DistinctBy(x => x.Id)
            .Select(x => new CompaniaIruc(x.Id, x.Nombre))
            .OrderBy(c => c.Nombre, StringComparer.InvariantCultureIgnoreCase)];
}

/// <summary>Sin <c>Iruc:Identidad:Address</c>: no hay lista (null), no una lista vacía.</summary>
internal sealed class CompaniasNoConfiguradas : ICompaniasPlataforma
{
    public Task<IReadOnlyList<CompaniaIruc>?> ListarAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<CompaniaIruc>?>(null);
}
