using Flit.Comparendos.Api.Modulos.Comun;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Dp.Cartas;
using Flit.Comparendos.Domain.Modelo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.TextosDp;

/// <param name="Nit">Solo dígitos y sin el de verificación: con él se guarda el cambio.</param>
/// <param name="EsLaEmpresa">Es el NIT de la propia empresa.</param>
/// <param name="TipoFlota"><c>Arrendada</c>, <c>Propia</c> o vacío: no se sabe, y la carta no dice quién tenía los vehículos.</param>
public sealed record FlotaPropietarioDto(string Nit, string? Nombre, bool EsLaEmpresa, string? TipoFlota);

public sealed record CambioFlota(string Nit, string? TipoFlota);

/// <summary>
/// DP 2.0 (S2.4): si cada propietario entrega sus vehículos a terceros o los usa él. Una empresa vigila varios NIT y cada carta es de uno
/// solo. La lista muestra el valor con el que sale la carta (<c>PreparadorCartas.FlotaAsync</c>): el del NIT vigilado y, para el NIT de la
/// propia empresa, el de su configuración si el vigilado no lo tiene.
/// </summary>
public static class TipoFlotaEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/textos-dp/tipo-flota");
        g.MapGet("", async (Guid? empresa, UsuarioActual usuario, ComparendosDb db, CancellationToken ct) =>
            Results.Ok(await ListaAsync(usuario.EmpresaLectura(empresa)!.Value, db, ct).ConfigureAwait(false))).RequirePermiso(Permisos.DpGenerar);
        g.MapPut("", Guardar).RequirePermiso(Permisos.DpTextos);
    }

    private static async Task<IReadOnlyList<FlotaPropietarioDto>> ListaAsync(Guid tenant, ComparendosDb db, CancellationToken ct)
    {
        var config = await db.ConfiguracionesEmpresa.AsNoTracking().FirstOrDefaultAsync(c => c.TenantId == tenant, ct).ConfigureAwait(false);
        var propio = Propio(config);
        var vigilados = await db.IdentificacionesMonitoreadas.AsNoTracking()
            .Where(n => n.TenantId == tenant && n.Activo && n.EliminadoEn == null && n.TipoDocumento == TipoDocumento.NIT)
            .Select(n => new { n.NumeroBase, n.NombreTitular, n.TipoFlota }).ToListAsync(ct).ConfigureAwait(false);
        var lista = vigilados.Select(n => new FlotaPropietarioDto(
            n.NumeroBase, n.NombreTitular ?? (n.NumeroBase == propio ? config!.EmpresaNombre : null), n.NumeroBase == propio,
            (n.TipoFlota ?? (n.NumeroBase == propio ? config!.TipoFlota : null))?.ToString())).ToList();
        if (propio is not null && lista.TrueForAll(n => n.Nit != propio))
            lista.Add(new(propio, config!.EmpresaNombre, true, config.TipoFlota?.ToString()));
        return [.. lista.OrderByDescending(n => n.EsLaEmpresa).ThenBy(n => n.Nombre ?? n.Nit, StringComparer.OrdinalIgnoreCase).ThenBy(n => n.Nit, StringComparer.Ordinal)];
    }

    private static async Task<IResult> Guardar(CambioFlota pedido, UsuarioActual usuario, Capacidades capacidades, ComparendosDb db, Auditoria auditoria, Reloj reloj, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(pedido);
        var tenant = usuario.EmpresaOperacion();
        TipoFlota? nueva = pedido.TipoFlota switch
        {
            null or "" => null,
            nameof(TipoFlota.Arrendada) => TipoFlota.Arrendada,
            nameof(TipoFlota.Propia) => TipoFlota.Propia,
            _ => throw new ReglaException("FLOTA_INVALIDA", "El tipo de flota es Arrendada o Propia, o queda sin definir."),
        };
        var config = await capacidades.DeAsync(tenant, ct, usuario.EmpresaNombre).ConfigureAwait(false);
        var esPropio = pedido.Nit is { Length: > 0 } && pedido.Nit == Propio(config);
        var nit = await db.IdentificacionesMonitoreadas
            .FirstOrDefaultAsync(n => n.TenantId == tenant && n.TipoDocumento == TipoDocumento.NIT && n.NumeroBase == pedido.Nit && n.EliminadoEn == null, ct).ConfigureAwait(false);
        if (!esPropio && nit is not { Activo: true })
            throw ReglaException.NoEncontrado("El NIT");

        // El de la propia empresa puede estar en los dos lados: se guardan iguales, para que borrar uno no deje asomar el otro.
        if (nit is not null && nit.TipoFlota != nueva)
        {
            auditoria.Registrar(tenant, "identificacion_monitoreada", nit.Id, "ACTUALIZAR", new CambioCampo("tipo_flota", nit.TipoFlota?.ToString(), nueva?.ToString()));
            (nit.TipoFlota, nit.ActualizadoEn, nit.ActualizadoPor) = (nueva, reloj.Ahora, usuario.Id);
        }

        if (esPropio && config.TipoFlota != nueva)
        {
            auditoria.Registrar(tenant, "configuracion_empresa", tenant, "ACTUALIZAR", new CambioCampo("tipo_flota", config.TipoFlota?.ToString(), nueva?.ToString()));
            (config.TipoFlota, config.ActualizadoEn, config.ActualizadoPor) = (nueva, reloj.Ahora, usuario.Id);
        }

        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(await ListaAsync(tenant, db, ct).ConfigureAwait(false));
    }

    private static string? Propio(ConfiguracionEmpresa? c) => PropietarioCarta.Documento(TipoDocumento.NIT, c?.EmpresaNit, null);
}
