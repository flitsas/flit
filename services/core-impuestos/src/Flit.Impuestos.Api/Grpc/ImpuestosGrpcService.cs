using Flit.Impuestos.Api.Modulos.Contactos;
using Flit.Impuestos.Api.Modulos.Credenciales;
using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Api.Plataforma;
using Flit.Impuestos.Domain.Liquidaciones;
using Flit.Impuestos.Grpc.V1;
using ContactoLiquidacion = Flit.Impuestos.Grpc.V1.ContactoLiquidacion;
using Flit.Platform.Sdk.Grpc;
using Grpc.Core;
using Microsoft.EntityFrameworkCore;

namespace Flit.Impuestos.Api.Grpc;

/// <summary>
/// <c>flit.impuestos.v1.ImpuestosService</c> (plan §5.3): el resumen de una empresa para el hub, con la forma de
/// <c>ObtenerResumenEmpresa</c> de los demás productos. La empresa sale de la metadata <c>x-flit-tenant-id</c> ya validada por el
/// interceptor del SDK y se abre un contexto con esa empresa fijada. Se mapea en <c>Program</c> en el puerto gRPC con
/// <c>RequireServiceToken</c> (scope <see cref="Scope"/>, audiencia <c>impuestos</c>); su primer consumidor es Diagnóstico (D5, D8).
/// </summary>
internal sealed class ImpuestosGrpcService(AlmacenCredenciales almacen, IProteccionImpuestos proteccion) : ImpuestosService.ImpuestosServiceBase
{
    /// <summary>Scope del token de servicio que pueden usar los consumidores (Diagnóstico) de este servicio.</summary>
    public const string Scope = "platform.impuestos";

    /// <summary>
    /// D4: el contacto del departamento o el general de la empresa de la metadata (contexto con la empresa fijada: nunca el de
    /// otra). Sin contacto, <c>encontrado=false</c>. No exige configuración de Impuestos (empresas solo con Diagnóstico, D8=a).
    /// </summary>
    public override async Task<ContactoLiquidacion> ResolverContactoLiquidacion(ResolverContactoLiquidacionRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        var empresa = PlatformServiceCaller.From(context).TenantId;
        await using var db = almacen.ContextoDe(empresa);
        var departamento = string.IsNullOrWhiteSpace(request.DepartamentoCodigo) ? null : request.DepartamentoCodigo.Trim();
        var c = await ResolucionContacto.ResolverAsync(db, proteccion, departamento, context.CancellationToken).ConfigureAwait(false);
        return c is null
            ? new ContactoLiquidacion { Encontrado = false }
            : new ContactoLiquidacion
            {
                Encontrado = true,
                ContactoId = c.Id.ToString(),
                Nombre = c.Nombre,
                Direccion = c.Direccion ?? string.Empty,
                MunicipioCodigo = c.MunicipioCodigo ?? string.Empty,
                DepartamentoCodigo = c.DepartamentoDireccion ?? string.Empty,
                Correo = c.Correo ?? string.Empty,
                Telefono = c.Telefono ?? string.Empty,
            };
    }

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
