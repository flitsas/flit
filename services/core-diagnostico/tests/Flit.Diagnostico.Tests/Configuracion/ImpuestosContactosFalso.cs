using System.Collections.Concurrent;
using Flit.Impuestos.Grpc.V1;
using Flit.Platform.Sdk.Grpc;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using Google.Rpc;
using Grpc.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Status = Grpc.Core.Status;

namespace Flit.Diagnostico.Tests.Configuracion;

/// <summary>Una llamada al doble: el rpc, el pedido, la empresa de la metadata <c>x-flit-tenant-id</c> y el plazo de la llamada.</summary>
public sealed record LlamadaImpuestos(string Metodo, IMessage Pedido, string? Empresa, DateTime? Plazo);

/// <summary>
/// Doble del cliente gRPC de <c>flit.impuestos.v1.ImpuestosService</c> (HU #14959 D5 y D8): guarda los contactos por la empresa de la
/// metadata (como core-impuestos, que abre el contexto con esa empresa), responde la cobertura de Antioquia (05) y Cundinamarca (25)
/// con esos contactos y la resolución con <see cref="Resolucion"/>. Con <see cref="Falla"/> toda llamada falla con esa excepción.
/// Registra cada llamada para verificar la empresa, el pedido y el plazo. No lo usa el servicio real.
/// </summary>
/// <example>
/// <code>
/// var falso = new ImpuestosContactosFalso();
/// await using var api = await ApiDePrueba.SinBaseAsync(configurar: falso.Registrar);
/// </code>
/// </example>
public sealed class ImpuestosContactosFalso : ImpuestosService.ImpuestosServiceClient
{
    public static readonly (string Codigo, string Nombre)[] Departamentos = [("05", "Antioquia"), ("25", "Cundinamarca")];

    public ConcurrentQueue<LlamadaImpuestos> Llamadas { get; } = new();

    public ConcurrentDictionary<string, List<ContactoLiquidacionAdministrado>> PorEmpresa { get; } = new(StringComparer.Ordinal);

    public ContactoLiquidacion Resolucion { get; set; } = new() { Encontrado = false };

    public Exception? Falla { get; set; }

    public void Registrar(WebApplicationBuilder b)
    {
        ArgumentNullException.ThrowIfNull(b);
        b.Services.AddSingleton<ImpuestosService.ImpuestosServiceClient>(this);
    }

    /// <summary>Un rechazo de core-impuestos con <c>google.rpc.ErrorInfo</c> (dominio flitsas.com) y su metadata.</summary>
    public static RpcException Rechazo(StatusCode codigo, string razon, params (string Clave, string Valor)[] metadata)
    {
        var info = new ErrorInfo { Reason = razon, Domain = PlatformErrorCodes.Domain };
        foreach (var (clave, valor) in metadata)
            info.Metadata[clave] = valor;
        return new Google.Rpc.Status { Code = (int)codigo, Message = "mensaje interno de core-impuestos", Details = { Any.Pack(info) } }.ToRpcException();
    }

    public static ContactoLiquidacionAdministrado Contacto(string nombre, bool aplicaTodos = false, string[]? departamentos = null, string correo = "") => new()
    {
        Id = Guid.NewGuid().ToString(),
        Nombre = nombre,
        AplicaTodos = aplicaTodos,
        Departamentos = { departamentos ?? [] },
        Correo = correo,
        ActualizadoEn = "2026-12-11T10:00:00Z",
    };

    public override AsyncUnaryCall<ListarContactosLiquidacionResponse> ListarContactosLiquidacionAsync(ListarContactosLiquidacionRequest request, CallOptions options) =>
        Responder(nameof(ListarContactosLiquidacionAsync), request, options, empresa =>
        {
            var r = new ListarContactosLiquidacionResponse();
            r.Contactos.AddRange(De(empresa));
            return r;
        });

    public override AsyncUnaryCall<GuardarContactoLiquidacionResponse> GuardarContactoLiquidacionAsync(GuardarContactoLiquidacionRequest request, CallOptions options) =>
        Responder(nameof(GuardarContactoLiquidacionAsync), request, options, empresa =>
        {
            var lista = PorEmpresa.GetOrAdd(empresa ?? string.Empty, _ => []);
            var id = request.ContactoId.Length > 0 ? request.ContactoId : Guid.NewGuid().ToString();
            if (request.ContactoId.Length > 0 && lista.RemoveAll(c => c.Id == request.ContactoId) == 0)
                throw Rechazo(StatusCode.NotFound, "CONTACTO_NO_ENCONTRADO");
            var guardado = new ContactoLiquidacionAdministrado
            {
                Id = id,
                Nombre = request.Nombre,
                AplicaTodos = request.AplicaTodos,
                Departamentos = { request.Departamentos },
                Direccion = request.Direccion,
                MunicipioCodigo = request.MunicipioCodigo,
                Correo = request.Correo,
                Telefono = request.Telefono,
                DepartamentoDireccion = request.DepartamentoDireccion,
                Celular = request.Celular,
                ActualizadoEn = "2026-12-11T10:00:00Z",
                ActualizadoPor = request.Actor,
            };
            lista.Add(guardado);
            return new GuardarContactoLiquidacionResponse { Contacto = guardado };
        });

    public override AsyncUnaryCall<EliminarContactoLiquidacionResponse> EliminarContactoLiquidacionAsync(EliminarContactoLiquidacionRequest request, CallOptions options) =>
        Responder(nameof(EliminarContactoLiquidacionAsync), request, options, empresa =>
        {
            if (!PorEmpresa.TryGetValue(empresa ?? string.Empty, out var lista) || lista.RemoveAll(c => c.Id == request.ContactoId) == 0)
                throw Rechazo(StatusCode.NotFound, "CONTACTO_NO_ENCONTRADO");
            return new EliminarContactoLiquidacionResponse();
        });

    public override AsyncUnaryCall<CoberturaContactosLiquidacionResponse> CoberturaContactosLiquidacionAsync(CoberturaContactosLiquidacionRequest request, CallOptions options) =>
        Responder(nameof(CoberturaContactosLiquidacionAsync), request, options, empresa =>
        {
            var contactos = De(empresa);
            var general = contactos.FirstOrDefault(c => c.AplicaTodos);
            var r = new CoberturaContactosLiquidacionResponse();
            foreach (var (codigo, nombre) in Departamentos)
            {
                var propio = contactos.FirstOrDefault(c => c.Departamentos.Contains(codigo));
                var cubre = propio ?? general;
                r.Departamentos.Add(new CoberturaDepartamentoContacto
                {
                    Codigo = codigo,
                    Nombre = nombre,
                    ContactoId = cubre?.Id ?? string.Empty,
                    ContactoNombre = cubre?.Nombre ?? string.Empty,
                    Fuente = propio is not null ? "PROPIO" : general is not null ? "GENERAL" : "SIN_CONFIGURACION",
                });
            }

            r.Habilitados = r.Departamentos.Count;
            r.ConContacto = r.Departamentos.Count(d => d.Fuente != "SIN_CONFIGURACION");
            r.UsanGeneral = r.Departamentos.Count(d => d.Fuente == "GENERAL");
            r.SinConfiguracion = r.Departamentos.Count(d => d.Fuente == "SIN_CONFIGURACION");
            return r;
        });

    public override AsyncUnaryCall<ResolverContactoLiquidacionResponse> ResolverContactoLiquidacionAsync(ResolverContactoLiquidacionRequest request, CallOptions options) =>
        Responder(nameof(ResolverContactoLiquidacionAsync), request, options, _ => new ResolverContactoLiquidacionResponse { Contacto = Resolucion });

    private List<ContactoLiquidacionAdministrado> De(string? empresa) =>
        PorEmpresa.TryGetValue(empresa ?? string.Empty, out var lista) ? [.. lista] : [];

    private AsyncUnaryCall<T> Responder<T>(string metodo, IMessage pedido, CallOptions options, Func<string?, T> respuesta)
        where T : class
    {
        var empresa = options.Headers?.GetValue(PlatformServiceCallInterceptor.TenantMetadata);
        Llamadas.Enqueue(new LlamadaImpuestos(metodo.Replace("Async", string.Empty, StringComparison.Ordinal), pedido, empresa, options.Deadline));
        Task<T> tarea;
        try
        {
            tarea = Falla is { } falla ? Task.FromException<T>(falla) : Task.FromResult(respuesta(empresa));
        }
        catch (RpcException ex)
        {
            tarea = Task.FromException<T>(ex);
        }

        return new AsyncUnaryCall<T>(tarea, Task.FromResult(new Metadata()), () => Status.DefaultSuccess, () => [], () => { });
    }
}
