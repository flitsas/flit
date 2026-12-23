using System.Globalization;
using Flit.Impuestos.Api.Modulos.Contactos;
using Flit.Impuestos.Api.Modulos.Credenciales;
using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Api.Plataforma;
using Flit.Impuestos.Domain.Liquidaciones;
using Flit.Impuestos.Grpc.V1;
using ContactoLiquidacion = Flit.Impuestos.Grpc.V1.ContactoLiquidacion;
using Flit.Platform.Sdk.Grpc;
using Google.Protobuf.WellKnownTypes;
using Google.Rpc;
using Grpc.Core;
using Microsoft.EntityFrameworkCore;
using GrpcStatusCode = Grpc.Core.StatusCode;

namespace Flit.Impuestos.Api.Grpc;

/// <summary>
/// <c>flit.impuestos.v1.ImpuestosService</c> (plan §5.3): el resumen de una empresa para el hub, con la forma de
/// <c>ObtenerResumenEmpresa</c> de los demás productos. La empresa sale de la metadata <c>x-flit-tenant-id</c> ya validada por el
/// interceptor del SDK y se abre un contexto con esa empresa fijada. Se mapea en <c>Program</c> en el puerto gRPC con
/// <c>RequireServiceToken</c> (scope <see cref="Scope"/>, audiencia <c>impuestos</c>); su primer consumidor es Diagnóstico (D5, D8).
/// La administración de contactos (D8) reutiliza <see cref="ServicioContactos"/> de D2 con la empresa de la metadata, también sin
/// configuración de Impuestos (D8=a); sus reglas viajan como estado gRPC con <c>google.rpc.ErrorInfo</c> (<see cref="ARpc"/>).
/// </summary>
internal sealed class ImpuestosGrpcService(AlmacenCredenciales almacen, IProteccionImpuestos proteccion, ServicioContactos contactos)
    : ImpuestosService.ImpuestosServiceBase
{
    /// <summary>Scope del token de servicio que pueden usar los consumidores (Diagnóstico) de este servicio.</summary>
    public const string Scope = "platform.impuestos";

    /// <summary>
    /// D4: el contacto del departamento o el general de la empresa de la metadata (contexto con la empresa fijada: nunca el de
    /// otra). Sin contacto, <c>encontrado=false</c>. No exige configuración de Impuestos (empresas solo con Diagnóstico, D8=a).
    /// </summary>
    public override async Task<ResolverContactoLiquidacionResponse> ResolverContactoLiquidacion(ResolverContactoLiquidacionRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        var empresa = PlatformServiceCaller.From(context).TenantId;
        await using var db = almacen.ContextoDe(empresa);
        var departamento = string.IsNullOrWhiteSpace(request.DepartamentoCodigo) ? null : request.DepartamentoCodigo.Trim();
        var c = await ResolucionContacto.ResolverAsync(db, proteccion, departamento, context.CancellationToken).ConfigureAwait(false);
        return new ResolverContactoLiquidacionResponse
        {
            Contacto = c is null
                ? new ContactoLiquidacion { Encontrado = false }
                : new ContactoLiquidacion
                {
                    Encontrado = true,
                    ContactoId = c.Id.ToString(),
                    Nombre = c.Nombre,
                    Direccion = c.Direccion ?? string.Empty,
                    MunicipioCodigo = c.MunicipioCodigo ?? string.Empty,
                    DepartamentoCodigo = c.DepartamentoDireccion ?? string.Empty,
                    DepartamentoNombre = DepartamentosDane.NombreMayusculas(c.DepartamentoDireccion) ?? string.Empty,
                    Correo = c.Correo ?? string.Empty,
                    Telefono = c.Telefono ?? string.Empty,
                    Celular = c.Celular ?? string.Empty,
                },
        };
    }

    /// <summary>D8: los contactos de la empresa de la metadata, con sus datos descifrados (primero el general).</summary>
    public override async Task<ListarContactosLiquidacionResponse> ListarContactosLiquidacion(ListarContactosLiquidacionRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var empresa = PlatformServiceCaller.From(context).TenantId;
        var respuesta = new ListarContactosLiquidacionResponse();
        respuesta.Contactos.AddRange((await contactos.ListarAsync(empresa, context.CancellationToken).ConfigureAwait(false)).Select(Administrado));
        return respuesta;
    }

    /// <summary>D8: crea (sin <c>contacto_id</c>) o reemplaza un contacto con las reglas y la unicidad de D2.</summary>
    public override async Task<GuardarContactoLiquidacionResponse> GuardarContactoLiquidacion(GuardarContactoLiquidacionRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        var empresa = PlatformServiceCaller.From(context).TenantId;
        Guid? id = null;
        if (request.ContactoId.Length > 0)
            id = Guid.TryParse(request.ContactoId, out var valor) ? valor : throw ARpc(ServicioContactos.NoEncontrado());
        var entrada = new ContactoEntrada(
            request.Nombre, request.AplicaTodos, [.. request.Departamentos], Vacio(request.Direccion), Vacio(request.MunicipioCodigo),
            Vacio(request.Correo), Vacio(request.Telefono), Vacio(request.DepartamentoDireccion), Vacio(request.Celular));
        try
        {
            return new GuardarContactoLiquidacionResponse
            {
                Contacto = Administrado(await contactos.GuardarAsync(empresa, id, entrada, Vacio(request.Actor), context.CancellationToken).ConfigureAwait(false)),
            };
        }
        catch (ReglaException ex)
        {
            throw ARpc(ex);
        }
    }

    /// <summary>D8: borra el contacto de la empresa de la metadata; el de otra empresa no existe para ella (NOT_FOUND).</summary>
    public override async Task<EliminarContactoLiquidacionResponse> EliminarContactoLiquidacion(EliminarContactoLiquidacionRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        var empresa = PlatformServiceCaller.From(context).TenantId;
        if (!Guid.TryParse(request.ContactoId, out var id))
            throw ARpc(ServicioContactos.NoEncontrado());
        try
        {
            await contactos.EliminarAsync(empresa, id, context.CancellationToken).ConfigureAwait(false);
            return new EliminarContactoLiquidacionResponse();
        }
        catch (ReglaException ex)
        {
            throw ARpc(ex);
        }
    }

    /// <summary>D8: los departamentos habilitados con el contacto que los cubre (propio, general o ninguno).</summary>
    public override async Task<CoberturaContactosLiquidacionResponse> CoberturaContactosLiquidacion(CoberturaContactosLiquidacionRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var empresa = PlatformServiceCaller.From(context).TenantId;
        var cobertura = await contactos.CoberturaAsync(empresa, context.CancellationToken).ConfigureAwait(false);
        var respuesta = new CoberturaContactosLiquidacionResponse
        {
            Habilitados = cobertura.Habilitados,
            ConContacto = cobertura.ConContacto,
            UsanGeneral = cobertura.UsanGeneral,
            SinConfiguracion = cobertura.SinConfiguracion,
        };
        respuesta.Departamentos.AddRange(cobertura.Departamentos.Select(f => new CoberturaDepartamentoContacto
        {
            Codigo = f.Departamento.Codigo,
            Nombre = f.Departamento.Nombre,
            ContactoId = f.Contacto?.Id.ToString() ?? string.Empty,
            ContactoNombre = f.Contacto?.Nombre ?? string.Empty,
            Fuente = f.Fuente,
        }));
        return respuesta;
    }

    /// <summary>
    /// Una regla de <see cref="ServicioContactos"/> como estado gRPC con <c>ErrorInfo{reason = código, domain = flitsas.com}</c> y, si
    /// aplica, <c>metadata.departamentos</c> (separados por coma) y <c>metadata.campo</c>: 409 → ALREADY_EXISTS, 404 → NOT_FOUND y el
    /// resto (422) → INVALID_ARGUMENT. El mensaje es el literal fijo de la regla: nunca datos de la petición.
    /// </summary>
    internal static RpcException ARpc(ReglaException regla)
    {
        ArgumentNullException.ThrowIfNull(regla);
        var info = new ErrorInfo { Reason = regla.Codigo, Domain = PlatformErrorCodes.Domain };
        if (regla.Departamentos is { Count: > 0 } departamentos)
            info.Metadata["departamentos"] = string.Join(',', departamentos);
        if (regla.Campo is { } campo)
            info.Metadata["campo"] = campo;
        var codigo = regla.Status switch
        {
            StatusCodes.Status409Conflict => GrpcStatusCode.AlreadyExists,
            StatusCodes.Status404NotFound => GrpcStatusCode.NotFound,
            _ => GrpcStatusCode.InvalidArgument,
        };
        return new Google.Rpc.Status { Code = (int)codigo, Message = regla.Message, Details = { Any.Pack(info) } }.ToRpcException();
    }

    private static ContactoLiquidacionAdministrado Administrado(ContactoDto c)
    {
        var r = new ContactoLiquidacionAdministrado
        {
            Id = c.Id.ToString(),
            Nombre = c.Nombre,
            AplicaTodos = c.AplicaTodos,
            Direccion = c.Direccion ?? string.Empty,
            MunicipioCodigo = c.MunicipioCodigo ?? string.Empty,
            Correo = c.Correo ?? string.Empty,
            Telefono = c.Telefono ?? string.Empty,
            DepartamentoDireccion = c.DepartamentoDireccion ?? string.Empty,
            Celular = c.Celular ?? string.Empty,
            ActualizadoEn = c.ActualizadoEn.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture),
            ActualizadoPor = c.ActualizadoPor ?? string.Empty,
        };
        r.Departamentos.AddRange(c.Departamentos);
        return r;
    }

    private static string? Vacio(string valor) => string.IsNullOrWhiteSpace(valor) ? null : valor;

    public override async Task<ObtenerResumenEmpresaResponse> ObtenerResumenEmpresa(ObtenerResumenEmpresaRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var empresa = PlatformServiceCaller.From(context).TenantId;
        await using var db = almacen.ContextoDe(empresa);
        var porEstado = await db.Set<Liquidacion>().AsNoTracking()
            .Where(l => l.TenantId == empresa)
            .GroupBy(l => l.Estado)
            .Select(g => new { Estado = g.Key, Total = g.Count() })
            .ToListAsync(context.CancellationToken).ConfigureAwait(false);
        return new ObtenerResumenEmpresaResponse
        {
            EnProceso = porEstado.Where(e => !CierreLote.EsTerminal(e.Estado)).Sum(e => e.Total),
            Finalizados = porEstado.Where(e => CierreLote.EsTerminal(e.Estado)).Sum(e => e.Total),
        };
    }
}
