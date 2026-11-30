using Flit.Comparendos.Api.Modulos.Comun;
using Flit.Comparendos.Api.Persistence;
using Grpc.Core;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Plataforma;

/// <summary>
/// HU #14778: el SuperAdmin de Trámites configura una empresa que quizá nunca pasó por el parametrizador de Comparendos. Antes de
/// escribir su agenda o sus NITs se la registra, igual que <c>POST /admin/empresas</c> (nombre y NIT de la plataforma, auditoría
/// «CREAR»). Idempotente: si ya existe no hace nada; sin el producto encendido responde 422 <c>PRODUCTO_NO_HABILITADO</c>. Si la
/// lista de empresas de la plataforma no responde se registra sin nombre y el parametrizador lo completa al abrir la empresa.
/// </summary>
public sealed class RegistroEmpresaBajoDemanda(ComparendosDb db, Capacidades capacidades, IProductosHabilitados productos, IEmpresasPlataforma plataforma, Auditoria auditoria)
{
    public async Task AsegurarAsync(Guid empresa, CancellationToken ct)
    {
        if (await db.ConfiguracionesEmpresa.AnyAsync(c => c.TenantId == empresa, ct).ConfigureAwait(false))
            return;
        if (!await productos.ComparendosHabilitadoAsync(empresa, ct).ConfigureAwait(false))
            throw new ReglaException("PRODUCTO_NO_HABILITADO", "La empresa no tiene el producto Comparendos habilitado.");

        EmpresaPlataforma? datos = null;
        try
        {
            datos = (await plataforma.ListarAsync(ct).ConfigureAwait(false))?.FirstOrDefault(e => e.Id == empresa);
        }
        catch (RpcException)
        {
            // Sin nombre ni NIT por ahora: se completan al abrir la empresa en el parametrizador.
        }

        var config = await capacidades.DeAsync(empresa, ct, datos?.Nombre).ConfigureAwait(false);
        config.EmpresaNit ??= datos?.NitBase;
        auditoria.Registrar(empresa, "configuracion_empresa", empresa, "CREAR",
            new CambioCampo("empresa_nombre", null, config.EmpresaNombre), new CambioCampo("empresa_nit", null, config.EmpresaNit));
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
    }
}
