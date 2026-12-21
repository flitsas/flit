using Flit.Iruc.Api.Catalogo;
using Flit.Iruc.Api.Habilitaciones;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Flit.Iruc.Api.Persistence;

internal sealed class HabilitacionesRepositorio(IrucDb db) : IHabilitacionesRepositorio
{
    public Task<Habilitacion?> ObtenerAsync(Guid id, CancellationToken ct) =>
        db.Habilitaciones.FirstOrDefaultAsync(h => h.Id == id, ct);

    public Task<Habilitacion?> ObtenerAsync(Guid tenantId, Guid servicioId, CancellationToken ct) =>
        db.Habilitaciones.FirstOrDefaultAsync(h => h.TenantId == tenantId && h.ServicioId == servicioId, ct);

    public async Task<IReadOnlyList<Habilitacion>> ListarAsync(Guid? tenantId, int pagina, int tamano, CancellationToken ct)
    {
        pagina = Math.Max(pagina, 1);
        tamano = Math.Clamp(tamano, 1, 100);
        return await db.Habilitaciones.AsNoTracking()
            .Where(h => tenantId == null || h.TenantId == tenantId)
            .OrderBy(h => h.NombreCliente).ThenBy(h => h.Id)
            .Skip((pagina - 1) * tamano).Take(tamano)
            .ToListAsync(ct).ConfigureAwait(false);
    }

    public void Agregar(Habilitacion habilitacion) => db.Habilitaciones.Add(habilitacion);

    public void Agregar(Recarga recarga) => db.Recargas.Add(recarga);

    public void Agregar(AvisoRecarga aviso) => db.AvisosRecarga.Add(aviso);

    public async Task<(int Total, IReadOnlyList<FilaRecarga> Filas)> RecargasAsync(
        Guid tenantId, DateTimeOffset? desde, DateTimeOffset? hasta, int saltar, int tomar, CancellationToken ct)
    {
        var q = db.Recargas.AsNoTracking().Where(r => r.TenantId == tenantId);
        if (desde is { } d)
            q = q.Where(r => r.RecargadoEn >= d);
        if (hasta is { } h)
            q = q.Where(r => r.RecargadoEn <= h);
        var total = await q.CountAsync(ct).ConfigureAwait(false);
        if (total <= saltar)
            return (total, []);
        var filas = await (
            from r in q
            join s in db.Servicios.AsNoTracking() on r.ServicioId equals s.Id
            orderby r.RecargadoEn descending, r.Id descending
            select new { r.Id, r.RecargadoEn, s.Codigo, s.Nombre, r.ValorPagado, r.Cupos, r.PrecioUnitario, r.SaldoAnterior, r.SaldoNuevo })
            .Skip(saltar).Take(tomar).ToListAsync(ct).ConfigureAwait(false);
        return (total, [.. filas.Select(x => new FilaRecarga(x.Id, x.RecargadoEn, x.Codigo, x.Nombre, x.ValorPagado, x.Cupos, x.PrecioUnitario, x.SaldoAnterior, x.SaldoNuevo))]);
    }

    public async Task GuardarAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new CambioConcurrenteException();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new CambioConcurrenteException();
        }
    }
}

internal sealed class CredencialesClienteRepositorio(IrucDb db) : ICredencialesClienteRepositorio
{
    public Task<CredencialCliente?> ObtenerAsync(Guid tenantId, Guid proveedorId, CancellationToken ct) =>
        db.CredencialesCliente.FirstOrDefaultAsync(c => c.TenantId == tenantId && c.ProveedorId == proveedorId, ct);

    public void Agregar(CredencialCliente credencial) => db.CredencialesCliente.Add(credencial);

    public async Task GuardarAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new CambioConcurrenteException();
        }
    }
}

internal sealed class AvisosRepositorio(IrucDb db) : IAvisosRepositorio
{
    public Task<PlantillaAviso?> ObtenerPlantillaAsync(int umbral, CancellationToken ct) =>
        db.PlantillasAviso.FirstOrDefaultAsync(p => p.Umbral == umbral, ct);

    public void Agregar(PlantillaAviso plantilla) => db.PlantillasAviso.Add(plantilla);

    public async Task<IReadOnlyList<AvisoCupo>> PendientesAsync(DateTimeOffset ahora, int maximo, CancellationToken ct) =>
        await db.AvisosCupo
            .Where(a => a.Estado == EstadoAviso.Pendiente && a.ProximoIntento <= ahora)
            .OrderBy(a => a.ProximoIntento).Take(Math.Clamp(maximo, 1, 200))
            .ToListAsync(ct).ConfigureAwait(false);

    public Task<Habilitacion?> ObtenerHabilitacionAsync(Guid id, CancellationToken ct) =>
        db.Habilitaciones.AsNoTracking().FirstOrDefaultAsync(h => h.Id == id, ct);

    public Task<Catalogo.ServicioCatalogo?> ObtenerServicioAsync(Guid id, CancellationToken ct) =>
        db.Servicios.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id, ct);

    public Task GuardarAsync(CancellationToken ct) => db.SaveChangesAsync(ct);
}

internal sealed class AvisosRecargaRepositorio(IrucDb db) : IAvisosRecargaRepositorio
{
    public async Task<IReadOnlyList<AvisoRecarga>> PendientesAsync(DateTimeOffset ahora, int maximo, CancellationToken ct) =>
        await db.AvisosRecarga
            .Where(a => a.Estado == EstadoAviso.Pendiente && a.ProximoIntento <= ahora)
            .OrderBy(a => a.ProximoIntento).Take(Math.Clamp(maximo, 1, 200))
            .ToListAsync(ct).ConfigureAwait(false);

    public Task<DatosAvisoRecarga?> ObtenerDatosAsync(Guid recargaId, CancellationToken ct) =>
        (from r in db.Recargas.AsNoTracking()
         join h in db.Habilitaciones.AsNoTracking() on r.HabilitacionId equals h.Id
         join s in db.Servicios.AsNoTracking() on r.ServicioId equals s.Id
         where r.Id == recargaId
         select new DatosAvisoRecarga(h.NombreCliente, s.Nombre, r.Cupos))
        .FirstOrDefaultAsync(ct);

    public Task GuardarAsync(CancellationToken ct) => db.SaveChangesAsync(ct);
}

internal sealed class ConsumosRepositorio(IrucDb db) : IConsumosRepositorio
{
    public void Agregar(Consumo consumo) => db.Consumos.Add(consumo);

    public void Agregar(AvisoCupo aviso) => db.AvisosCupo.Add(aviso);

    public Task<bool> ExisteAvisoAsync(Guid habilitacionId, int ciclo, int umbralMinimo, CancellationToken ct) =>
        db.AvisosCupo.AnyAsync(a => a.HabilitacionId == habilitacionId && a.Ciclo == ciclo && a.Umbral >= umbralMinimo, ct);

    public Task GuardarAsync(CancellationToken ct) => db.SaveChangesAsync(ct);

    public async Task GuardarAvisoAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Otra consulta simultánea ya generó este aviso: es justo lo que se quería (uno por ciclo).
            foreach (var entrada in db.ChangeTracker.Entries<AvisoCupo>().Where(e => e.State == EntityState.Added).ToList())
                entrada.State = EntityState.Detached;
        }
    }

    public async Task<ConsumoDetallado?> ObtenerDetalleAsync(Guid id, CancellationToken ct)
    {
        var fila = await (
            from c in db.Consumos.AsNoTracking()
            join s in db.Servicios.AsNoTracking() on c.ServicioId equals s.Id
            where c.Id == id
            select new { c.Id, c.OcurridoEn, s.Codigo, s.Nombre, c.TenantId, c.Usuario, c.NombreUsuario, c.Origen, c.Resultado, c.PrecioCobrado, c.ContenidoCifrado, c.Placa })
            .SingleOrDefaultAsync(ct).ConfigureAwait(false);
        return fila is null ? null : new ConsumoDetallado(fila.Id, fila.OcurridoEn, fila.Codigo, fila.Nombre, fila.TenantId, fila.Usuario, fila.NombreUsuario, fila.Origen, fila.Resultado.ToString(), fila.PrecioCobrado, fila.ContenidoCifrado, fila.Placa);
    }

    public async Task<IReadOnlyList<ItemHistorial>> HistorialAsync(Guid? tenantId, FiltroHistorial f, CancellationToken ct)
    {
        var pagina = Math.Max(f.Pagina, 1);
        var tamano = Math.Clamp(f.Tamano, 1, 100);
        var filas = await (
            from c in db.Consumos.AsNoTracking()
            join s in db.Servicios.AsNoTracking() on c.ServicioId equals s.Id
            join h in db.Habilitaciones.AsNoTracking() on c.HabilitacionId equals h.Id
            where (tenantId == null || c.TenantId == tenantId)
                && (f.Desde == null || c.OcurridoEn >= f.Desde)
                && (f.Hasta == null || c.OcurridoEn <= f.Hasta)
                && (f.Servicio == null || s.Codigo == f.Servicio)
                && (f.Resultado == null || c.Resultado == f.Resultado)
            orderby c.OcurridoEn descending, c.Id descending
            select new { c.Id, c.OcurridoEn, s.Codigo, s.Nombre, c.Usuario, c.NombreUsuario, c.Origen, c.Resultado, c.PrecioCobrado, c.TenantId, h.NombreCliente, c.Placa })
            .Skip((pagina - 1) * tamano).Take(tamano)
            .ToListAsync(ct).ConfigureAwait(false);
        return [.. filas.Select(x => new ItemHistorial(x.Id, x.OcurridoEn, x.Codigo, x.Nombre, x.Usuario, x.Origen, x.Resultado.ToString(), x.PrecioCobrado, x.NombreUsuario, x.TenantId, x.NombreCliente, x.Placa))];
    }

    private IQueryable<Consumo> Filtrar(Guid? tenantId, CriterioConsulta criterio)
    {
        var q = db.Consumos.AsNoTracking();
        if (tenantId is { } tenant)
            q = q.Where(c => c.TenantId == tenant);
        if (criterio.Desde is { } desde)
            q = q.Where(c => c.OcurridoEn >= desde);
        if (criterio.HastaExclusivo is { } hasta)
            q = q.Where(c => c.OcurridoEn < hasta);
        if (criterio.Servicios.Count > 0)
        {
            var codigos = criterio.Servicios.ToArray();
            q = q.Where(c => db.Servicios.Any(s => s.Id == c.ServicioId && codigos.Contains(s.Codigo)));
        }

        if (criterio.Resultados.Count > 0)
        {
            var resultados = criterio.Resultados.ToArray();
            q = q.Where(c => resultados.Contains(c.Resultado));
        }

        if (criterio.Placas.Count > 0)
        {
            var placas = criterio.Placas.ToArray();
            q = q.Where(c => c.Placa != null && placas.Contains(c.Placa));
        }

        return q;
    }

    public async Task<decimal> TotalCobradoAsync(Guid? tenantId, CriterioConsulta criterio, CancellationToken ct) =>
        await Filtrar(tenantId, criterio).SumAsync(c => (decimal?)c.PrecioCobrado, ct).ConfigureAwait(false) ?? 0m;

    public async Task<(int Total, IReadOnlyList<FilaConsultaPersonalizada> Filas)> BuscarAsync(
        Guid? tenantId, CriterioConsulta criterio, int saltar, int tomar, CancellationToken ct)
    {
        var q = Filtrar(tenantId, criterio);
        var total = await q.CountAsync(ct).ConfigureAwait(false);
        if (total <= saltar)
            return (total, []);

        var unidas =
            from c in q
            join s in db.Servicios.AsNoTracking() on c.ServicioId equals s.Id
            join h in db.Habilitaciones.AsNoTracking() on c.HabilitacionId equals h.Id
            select new { c.Id, c.OcurridoEn, Servicio = s.Nombre, c.Resultado, c.NombreUsuario, c.Placa, h.NombreCliente, c.PrecioCobrado, c.Origen };
        var ordenadas = criterio.PorServicio
            ? unidas.OrderBy(x => x.Servicio).ThenByDescending(x => x.OcurridoEn).ThenByDescending(x => x.Id)
            : unidas.OrderByDescending(x => x.OcurridoEn).ThenByDescending(x => x.Id);
        var filas = await ordenadas.Skip(saltar).Take(tomar).ToListAsync(ct).ConfigureAwait(false);
        return (total, [.. filas.Select(x => new FilaConsultaPersonalizada(x.Id, x.OcurridoEn, x.Servicio, x.Resultado, x.NombreUsuario, x.Placa, x.NombreCliente, x.PrecioCobrado, x.Origen))]);
    }

    public async Task<IReadOnlyList<FilaReporte>> ReporteAsync(Guid? tenantId, DateTimeOffset desde, DateTimeOffset hasta, bool conMargen, CancellationToken ct)
    {
        var filas = await (
            from c in db.Consumos.AsNoTracking()
            join h in db.Habilitaciones.AsNoTracking() on c.HabilitacionId equals h.Id
            join s in db.Servicios.AsNoTracking() on c.ServicioId equals s.Id
            where (tenantId == null || c.TenantId == tenantId) && c.OcurridoEn >= desde && c.OcurridoEn <= hasta
            group c by new { c.TenantId, h.NombreCliente, s.Codigo, s.Nombre } into g
            orderby g.Key.NombreCliente, g.Key.Codigo
            select new
            {
                g.Key.TenantId, g.Key.NombreCliente, g.Key.Codigo, g.Key.Nombre,
                Consultas = g.Count(),
                Exitosas = g.Count(x => x.Resultado == ResultadoConsumo.Exitosa),
                Ingreso = g.Sum(x => x.PrecioCobrado),
                Costo = g.Sum(x => x.CostoUnitario),
            }).Take(1000).ToListAsync(ct).ConfigureAwait(false);
        return [.. filas.Select(x => new FilaReporte(
            x.TenantId, x.NombreCliente, x.Nombre, x.Consultas, x.Exitosas, x.Consultas - x.Exitosas, x.Ingreso,
            conMargen ? x.Costo : null, conMargen ? x.Ingreso - x.Costo : null))];
    }

    public async Task<IReadOnlyList<FilaPorUsuario>> PorUsuarioAsync(Guid? tenantId, DateTimeOffset desde, DateTimeOffset hasta, CancellationToken ct)
    {
        var filas = await db.Consumos.AsNoTracking()
            .Where(c => (tenantId == null || c.TenantId == tenantId) && c.OcurridoEn >= desde && c.OcurridoEn <= hasta)
            .GroupBy(c => c.Usuario)
            .Select(g => new
            {
                Usuario = g.Key,
                Nombre = g.Max(x => x.NombreUsuario),
                Consultas = g.Count(),
                Exitosas = g.Count(x => x.Resultado == ResultadoConsumo.Exitosa),
                Gasto = g.Sum(x => x.PrecioCobrado),
            })
            .OrderByDescending(x => x.Gasto).ThenByDescending(x => x.Consultas).ThenBy(x => x.Usuario)
            .Take(1000).ToListAsync(ct).ConfigureAwait(false);
        return [.. filas.Select(x => new FilaPorUsuario(
            x.Usuario, string.IsNullOrWhiteSpace(x.Nombre) ? x.Usuario : x.Nombre, x.Consultas, x.Exitosas, x.Consultas - x.Exitosas, x.Gasto))];
    }

    public async Task<IReadOnlyDictionary<Guid, decimal>> GastoPorHabilitacionAsync(Guid tenantId, DateTimeOffset desde, CancellationToken ct) =>
        await db.Consumos.AsNoTracking()
            .Where(c => c.TenantId == tenantId && c.OcurridoEn >= desde)
            .GroupBy(c => c.HabilitacionId)
            .Select(g => new { Id = g.Key, Gasto = g.Sum(x => x.PrecioCobrado) })
            .ToDictionaryAsync(x => x.Id, x => x.Gasto, ct).ConfigureAwait(false);
}
